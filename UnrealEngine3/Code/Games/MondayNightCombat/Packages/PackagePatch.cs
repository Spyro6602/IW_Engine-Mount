using System.Buffers.Binary;

namespace UnrealEngine3.MondayNightCombat;

/// <summary>Apply an installed delta in memory without changing the Steam installation.</summary>
internal sealed class PackagePatch : MemoryStream
{
	const int PageSize = 1024 * 1024;
	readonly record struct Range( int Source, int Target, int Count, int Next );
	readonly PooledBuffer<byte> storage;

	PackagePatch( PooledBuffer<byte> storage, int size ) : base( storage.Rent( size ), 0, size, false )
	{
		this.storage = storage;
	}

	protected override void Dispose( bool disposing )
	{
		base.Dispose( disposing );
		if ( disposing ) storage.Dispose();
	}

	public static PackagePatch Apply( Stream original, Stream patch )
	{
		Span<byte> header = stackalloc byte[32];
		patch.ReadExactly( header );
		if ( !header[..8].SequenceEqual( "BSDIFF40"u8 ) ) throw new InvalidDataException( "Unsupported package delta" );
		int diff = checked(32 + Number( header[8..] ));
		int extra = checked(diff + Number( header[16..] ));
		int size = Number( header[24..] );
		if ( diff <= 32 || extra <= diff || extra >= patch.Length || size is < 1 or > 268435456 )
			throw new InvalidDataException( "Invalid patch bounds" );

		var result = new PackagePatch( new PooledBuffer<byte>(), size );
		try
		{
			result.Decode( original, patch, diff, extra );
			return result;
		}
		catch
		{
			result.Dispose();
			throw;
		}
	}

	void Decode( Stream original, Stream patch, int diff, int extra )
	{
		var output = storage.Span;
		int length = checked((int)original.Length);
		// The patch jumps backwards and forwards through the old file. Bucket the
		// additions by source page so we only need one sequential pass over it.
		var pages = new int[(length + PageSize - 1) / PageSize];
		using var ranges = new PooledBuffer<Range>();
		using var commands = new BZipReader( patch, 32 );
		using var changes = new BZipReader( patch, diff );
		using var literals = new BZipReader( patch, extra );
		Span<byte> triple = stackalloc byte[24];
		int src = 0, dst = 0;
		while ( dst < output.Length )
		{
			commands.Read( triple );
			int count = Number( triple ), append = Number( triple[8..] ), seek = Number( triple[16..] );
			changes.Read( output.Slice( dst, count ) );
			int stop = Math.Min( length, checked(src + count) );
			for ( int from = Math.Max( 0, src ); from < stop; )
			{
				int page = from / PageSize;
				int start = from % PageSize;
				int n = Math.Min( PageSize - start, stop - from );
				ranges.Append( 1 )[0] = new( start, checked(dst + from - src), n, pages[page] );
				pages[page] = ranges.Span.Length;
				from += n;
			}
			src = checked(src + count + seek);
			dst += count;
			literals.Read( output.Slice( dst, append ) );
			dst += append;
		}

		using var source = new PooledBuffer<byte>();
		foreach ( int head in pages )
		{
			source.Rent( (int)Math.Min( PageSize, original.Length - original.Position ) );
			original.ReadExactly( source.Span );
			for ( int i = head; i != 0; )
			{
				var range = ranges.Span[i - 1];
				var data = source.Span.Slice( range.Source, range.Count );
				var dest = output.Slice( range.Target, range.Count );
				for ( int j = 0; j < dest.Length; j++ ) dest[j] += data[j];
				i = range.Next;
			}
		}
	}

	static int Number( ReadOnlySpan<byte> bytes )
	{
		long raw = BinaryPrimitives.ReadInt64LittleEndian( bytes );
		int value = checked((int)(raw & long.MaxValue));
		return raw < 0 ? -value : value;
	}
}
