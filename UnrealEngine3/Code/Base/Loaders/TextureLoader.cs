namespace UnrealEngine3;

internal sealed class TextureLoader( Package package, int id ) : ResourceLoader<GameMount>
{
	readonly record struct Mip( int Offset, int Size, int Bytes, bool Compressed );

	protected override object Load()
	{
		using var stream = package.Open();
		using var buffer = new PooledBuffer<byte>();
		var reader = package.ReadHeader( stream, id, buffer );
		string format = null;
		int width = 0, height = 0;
		while ( reader.Property( out var key, out var value ) )
		{
			if ( key.SequenceEqual( "SizeX"u8 ) ) width = value.Int();
			if ( key.SequenceEqual( "SizeY"u8 ) ) height = value.Int();
			if ( key.SequenceEqual( "Format"u8 ) ) format = value.Name();
		}

		var imageFormat = format switch
		{
			"PF_DXT1" => ImageFormat.DXT1,
			"PF_DXT5" => ImageFormat.DXT5,
			"PF_V8U8" => ImageFormat.IA88,
			"PF_G8" => ImageFormat.I8,
			"PF_A8R8G8B8" => ImageFormat.BGRA8888,
			_ => throw new InvalidDataException( $"Unsupported texture format {format}" )
		};

		reader.Skip( 16 ); // Stripped source art
		int levels = reader.Int();
		if ( levels is < 1 or > 15 ) throw new InvalidDataException( "Invalid mip count" );
		var mips = new Mip[levels];
		stream.Position -= reader.Remaining;
		Span<byte> header = stackalloc byte[16];
		for ( int i = 0; i < levels; i++ )
		{
			stream.ReadExactly( header );
			var bulk = new Reader( header );
			int flags = bulk.Int(), count = bulk.Int(), size = bulk.Int(), offset = bulk.Int();
			if ( flags is not (0 or 16) || offset != stream.Position || size < 0 || size > stream.Length - offset )
				throw new InvalidDataException( "Invalid inline texture data" );
			mips[i] = new( offset, size, count, flags == 16 );
			stream.Position += size + 8L; // Dimensions follow the payload
		}

		return Texture.Create( width, height, imageFormat ).WithName( Path ).WithMipSource( levels, ReadMips ).Finish();

		void ReadMips( TextureMipRequest request )
		{
			using var input = package.Open();
			using var scratch = new PooledBuffer<byte>();
			for ( int i = 0; i < request.Count; i++ )
			{
				var mip = mips[request[i].Level];
				var output = request[i].Data;
				if ( mip.Bytes != output.Length ) throw new InvalidDataException( "Invalid mip size" );
				input.Position = mip.Offset;
				if ( mip.Compressed )
				{
					scratch.Rent( mip.Size );
					input.ReadExactly( scratch.Span );
					Lzo.Decode( scratch.Span, output );
				}
				else input.ReadExactly( output );

				// V8U8 stores signed tangent-space XY. Bias to two UNORM channels in place.
				if ( imageFormat == ImageFormat.IA88 )
					for ( int j = 0; j < output.Length; j++ ) output[j] ^= 128;
			}
		}
	}
}
