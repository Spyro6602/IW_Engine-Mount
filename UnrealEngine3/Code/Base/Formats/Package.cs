using System.Buffers.Binary;
using System.Text;

namespace UnrealEngine3;

/// <summary>UE3 object directory. Offsets are relative to the logical, uncompressed package.</summary>
internal sealed class Package
{
	readonly BaseFileSystem files;
	readonly string path;
	public readonly string Name;

	readonly byte[] names;
	readonly int[] offsets;
	readonly Entry[] imports;
	readonly Entry[] exports;

	readonly record struct Entry( int Outer, int Name, int Number, int Class, int Offset, int Size );

	public Package( BaseFileSystem files, string path, int version, Stream input = null )
	{
		this.files = files;
		this.path = path;
		Name = Path.GetFileNameWithoutExtension( path );

		using var owned = input == null ? files.OpenRead( path ) : null;
		var stream = input ?? owned;
		Span<byte> header = stackalloc byte[128];
		stream.ReadExactly( header );
		var r = new Reader( header );
		if ( r.Int() != unchecked((int)0x9E2A83C1) || r.Int() != version )
			throw new InvalidDataException( $"Unsupported package {path}" );

		r.Skip( 4 ); // Header size
		r.SkipString(); // Folder
		r.Skip( 4 ); // Package flags
		int nameCount = r.Int(), nameOffset = r.Int();
		int exportCount = r.Int(), exportOffset = r.Int();
		int importCount = r.Int(), importOffset = r.Int();
		int end = r.Int();
		if ( nameOffset < 0 || nameOffset > importOffset || importOffset > exportOffset || exportOffset > end ||
			end > stream.Length || end - nameOffset > 64 * 1024 * 1024 ||
			(uint)nameCount > (importOffset - nameOffset) / 12 || (uint)importCount > (exportOffset - importOffset) / 28 ||
			(uint)exportCount > (end - exportOffset) / 68 )
			throw new InvalidDataException( $"Invalid package directory {path}" );

		using var buffer = new PooledBuffer<byte>();
		buffer.Rent( end - nameOffset );
		stream.Position = nameOffset;
		stream.ReadExactly( buffer.Span );

		// Keep the encoded name table. Most strings (scripts, properties, etc.) are never used.
		names = buffer.Span[..(importOffset - nameOffset)].ToArray();
		offsets = new int[nameCount];
		r = new Reader( names );
		for ( int i = 0; i < nameCount; i++ )
		{
			offsets[i] = names.Length - r.Remaining;
			r.SkipString();
			r.Skip( 8 );
		}

		imports = new Entry[importCount];
		r = new Reader( buffer.Span[(importOffset - nameOffset)..] );
		for ( int i = 0; i < importCount; i++ )
		{
			r.Skip( 16 );
			imports[i] = new( r.Int(), r.Int(), r.Int(), 0, 0, 0 );
		}

		exports = new Entry[exportCount];
		r = new Reader( buffer.Span[(exportOffset - nameOffset)..] );
		for ( int i = 0; i < exportCount; i++ )
		{
			int type = r.Int();
			r.Skip( 4 );
			int outer = r.Int(), name = r.Int(), number = r.Int();
			r.Skip( 12 );
			int size = r.Int(), pos = r.Int();
			exports[i] = new( outer, name, number, type, pos, size );
			r.Skip( 4 );
			r.Skip( checked(20 + r.Int() * 4) );
		}
	}

	public int Count => exports.Length;
	public int Offset( int id ) => Object( id ).Offset;
	public int Outer( int id ) => Object( id ).Outer;
	ref readonly Entry Object( int id ) => ref id > 0 ? ref exports[id - 1] : ref imports[-id - 1];

	public ReadOnlySpan<byte> Class( int id )
	{
		int type = Object( id ).Class;
		return type < 0 ? AnsiName( Object( type ).Name ) : default;
	}

	public ReadOnlySpan<byte> AnsiName( int index )
	{
		var data = names.AsSpan( offsets[index] );
		int count = BinaryPrimitives.ReadInt32LittleEndian( data );
		return count > 0 ? data.Slice( 4, count - 1 ) : default;
	}

	public string Text( int index, int number = 0 )
	{
		var data = names.AsSpan( offsets[index] );
		int count = BinaryPrimitives.ReadInt32LittleEndian( data );
		var value = count < 0 ? Encoding.Unicode.GetString( data.Slice( 4, (-count - 1) * 2 ) )
			: Encoding.Latin1.GetString( AnsiName( index ) );
		return number == 0 ? value : $"{value}_{number - 1}";
	}

	public bool IsThumbnail( int id ) => AnsiName( Object( id ).Name ).SequenceEqual( "ThumbnailTexture"u8 );
	public string ObjectName( int id ) => Text( Object( id ).Name, Object( id ).Number );

	public string ObjectPath( int id, bool includePackage = true )
	{
		var result = ObjectName( id );
		for ( int depth = 0; ; depth++ )
		{
			int outer = Object( id ).Outer;
			if ( outer == 0 ) return id < 0 || !includePackage ? result : $"{Name}/{result}";
			if ( depth > 32 ) throw new InvalidDataException( "Invalid object hierarchy" );
			result = $"{ObjectName( outer )}/{result}";
			id = outer;
		}
	}

	public Stream Open() => files.OpenRead( path );

	public Reader Read( int id, PooledBuffer<byte> buffer )
	{
		using var stream = Open();
		return ReadHeader( stream, id, buffer, int.MaxValue );
	}

	public Reader ReadHeader( Stream stream, int id, PooledBuffer<byte> buffer, int limit = 4096 )
	{
		ref readonly var entry = ref exports[id - 1];
		if ( entry.Offset < 0 || entry.Size < 4 || entry.Size > stream.Length - entry.Offset )
			throw new InvalidDataException( "Invalid export range" );
		buffer.Rent( Math.Min( entry.Size, limit ) );
		stream.Position = entry.Offset;
		stream.ReadExactly( buffer.Span );
		return new Reader( buffer.Span[4..], this ); // Net index
	}
}
