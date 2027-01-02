namespace UnrealEngine3;

/// <summary>Seekable view of the logical offsets in a chunk-compressed UE3 package.</summary>
internal sealed class ChunkStream : Stream
{
	readonly record struct Chunk( int Start, int Length, int Offset, int Size );

	readonly Stream source;
	readonly Chunk[] chunks;
	readonly PooledBuffer<byte> compressed = new();
	readonly PooledBuffer<byte> decoded = new();
	int current = -1;

	public ChunkStream( Stream source )
	{
		this.source = source;
		Span<byte> header = stackalloc byte[117];
		source.ReadExactly( header );
		var reader = new Reader( header );
		reader.Skip( 12 );
		reader.SkipString();
		reader.Skip( 48 ); // Flags, directory offsets, dependency and import tables
		reader.Skip( 16 ); // GUID
		reader.Skip( checked(reader.Int() * 12 + 8) ); // Generations, engine and cooker versions
		if ( reader.Int() != 2 ) throw new InvalidDataException( "Expected LZO package compression" );
		int count = reader.Int();
		if ( count is < 1 or > 65536 ) throw new InvalidDataException( "Invalid chunk count" );

		compressed.Rent( count * 16 );
		source.ReadExactly( compressed.Span );
		var table = new Reader( compressed.Span );
		chunks = new Chunk[count];
		int end = 0;
		for ( int i = 0; i < count; i++ )
		{
			var chunk = new Chunk( table.Int(), table.Int(), table.Int(), table.Int() );
			if ( (i > 0 && chunk.Start != end) || chunk.Length is < 1 or > 16777216 ||
				chunk.Size is < 1 or > 16777216 || chunk.Offset < 0 || chunk.Offset > source.Length - chunk.Size )
				throw new InvalidDataException( "Invalid compressed package range" );
			end = checked(chunk.Start + chunk.Length);
			chunks[i] = chunk;
		}
		Length = end;
	}

	public override long Length { get; }
	public override long Position { get; set; }
	public override bool CanSeek => true;
	public override bool CanRead => true;
	public override bool CanWrite => false;
	public override void Flush() { }
	public override void SetLength( long value ) => throw new NotSupportedException();
	public override void Write( byte[] buffer, int offset, int count ) => throw new NotSupportedException();
	public override long Seek( long offset, SeekOrigin origin ) => Position = origin switch
	{
		SeekOrigin.Begin => offset,
		SeekOrigin.Current => Position + offset,
		SeekOrigin.End => Length + offset,
		_ => throw new ArgumentOutOfRangeException( nameof( origin ) )
	};

	public override int Read( byte[] buffer, int offset, int count ) => Read( buffer.AsSpan( offset, count ) );

	public override int Read( Span<byte> buffer )
	{
		if ( buffer.IsEmpty || Position >= Length ) return 0;
		int pos = checked((int)Position);
		if ( pos < chunks[0].Start )
		{
			source.Position = pos;
			int length = Math.Min( buffer.Length, chunks[0].Start - pos );
			source.ReadExactly( buffer[..length] );
			Position += length;
			return length;
		}

		if ( current < 0 || (uint)(pos - chunks[current].Start) >= chunks[current].Length )
		{
			int low = 0, high = chunks.Length;
			while ( high - low > 1 )
			{
				int mid = (low + high) / 2;
				if ( chunks[mid].Start <= pos ) low = mid;
				else high = mid;
			}
			var chunk = chunks[low];
			source.Position = chunk.Offset;
			compressed.Rent( chunk.Size );
			source.ReadExactly( compressed.Span );
			decoded.Rent( chunk.Length );
			Lzo.Decode( compressed.Span, decoded.Span );
			current = low;
		}

		var data = decoded.Span[(pos - chunks[current].Start)..];
		int copied = Math.Min( buffer.Length, data.Length );
		data[..copied].CopyTo( buffer );
		Position += copied;
		return copied;
	}

	protected override void Dispose( bool disposing )
	{
		if ( disposing )
		{
			compressed.Dispose();
			decoded.Dispose();
		}
		base.Dispose( disposing );
	}
}
