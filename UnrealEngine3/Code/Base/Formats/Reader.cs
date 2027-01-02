using System.Buffers.Binary;

namespace UnrealEngine3;

internal ref struct Reader( ReadOnlySpan<byte> data, Package package = null )
{
	ReadOnlySpan<byte> bytes = data;
	public int Remaining => bytes.Length;
	public ReadOnlySpan<byte> Take( int count )
	{
		var value = bytes[..count];
		bytes = bytes[count..];
		return value;
	}

	public void Skip( int count ) => Take( count );
	public byte Byte() => Take( 1 )[0];
	public ushort Short() => BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) );
	public int Int() => BinaryPrimitives.ReadInt32LittleEndian( Take( 4 ) );
	public float Float() => BinaryPrimitives.ReadSingleLittleEndian( Take( 4 ) );
	public float Half() => (float)BinaryPrimitives.ReadHalfLittleEndian( Take( 2 ) );
	public Vector3 Direction() => new Vector3( Byte() - 127.5f, 127.5f - Byte(), Byte() - 127.5f ).Normal;
	public Vector3 Vector() => new( Float(), -Float(), Float() );
	public string Name() => package.Text( Int(), Int() );

	public void SkipString()
	{
		int size = Int();
		Skip( size < 0 ? checked(-2 * size) : size );
	}

	public ReadOnlySpan<byte> Array( int stride )
	{
		if ( Int() != stride ) throw new InvalidDataException( "Unexpected array stride" );
		return Take( checked(Int() * stride) );
	}

	public bool Property( out ReadOnlySpan<byte> key, out Reader value )
	{
		key = package.AnsiName( Int() );
		Skip( 4 );
		value = default;
		if ( key.SequenceEqual( "None"u8 ) ) return false;

		var type = package.AnsiName( Int() );
		Skip( 4 );
		int size = Int();
		Skip( 4 ); // Array index
		if ( type.SequenceEqual( "StructProperty"u8 ) || type.SequenceEqual( "ByteProperty"u8 ) ) Skip( 8 );
		if ( type.SequenceEqual( "BoolProperty"u8 ) ) size = 4;
		value = new Reader( Take( size ), package );
		return true;
	}

	public void SkipProperties()
	{
		while ( Property( out _, out _ ) ) { }
	}
}
