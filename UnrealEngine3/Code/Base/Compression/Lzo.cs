namespace UnrealEngine3;

/// <summary>LZO1X blocks in an FCompressedChunkHeader. Each block has its own match history.</summary>
internal static class Lzo
{
	public static void Decode( ReadOnlySpan<byte> data, Span<byte> output )
	{
		var reader = new Reader( data );
		if ( reader.Int() != unchecked((int)0x9E2A83C1) ) throw new InvalidDataException( "Invalid compressed chunk" );
		int blockSize = reader.Int();
		int packed = reader.Int();
		if ( blockSize <= 0 || reader.Int() != output.Length ) throw new InvalidDataException( "Invalid chunk size" );
		int count = (output.Length - 1) / blockSize + 1;
		var table = new Reader( reader.Take( checked(count * 8) ) );
		if ( packed != reader.Remaining ) throw new InvalidDataException( "Invalid compressed size" );

		for ( int i = 0; i < count; i++ )
		{
			int size = table.Int(), length = table.Int();
			if ( length != Math.Min( blockSize, output.Length ) ) throw new InvalidDataException( "Invalid block size" );
			DecodeBlock( reader.Take( size ), output[..length] );
			output = output[length..];
		}
	}

	static int Length( ref Reader input, int value, int mask )
	{
		if ( (value & mask) != 0 ) return value & mask;

		int length = mask;
		int next;
		while ( (next = input.Byte()) == 0 ) length = checked(length + 255);
		return checked(length + next);
	}

	static void DecodeBlock( ReadOnlySpan<byte> data, Span<byte> output )
	{
		var input = new Reader( data );
		int written = 0;
		int token = input.Byte();
		int literals = token > 17 ? token - 17 : 0;
		if ( literals > 0 )
		{
			input.Take( literals ).CopyTo( output );
			written = literals;
			token = input.Byte();
		}

		while ( true )
		{
			if ( token < 16 && literals == 0 )
			{
				literals = Length( ref input, token, 15 ) + 3;
				input.Take( literals ).CopyTo( output[written..] );
				written += literals;
				token = input.Byte();
			}

			int distance, length;
			if ( token >= 64 )
			{
				length = (token >> 5) + 1;
				distance = 1 + ((token >> 2) & 7) + (input.Byte() << 3);
			}
			else if ( token >= 16 )
			{
				bool far = token < 32;
				length = Length( ref input, token, far ? 7 : 31 ) + 2;
				int high = far ? (token & 8) << 11 : 0;
				token = input.Short();
				distance = high + (token >> 2);
				if ( far && distance == 0 )
				{
					if ( written != output.Length || input.Remaining != 0 ) throw new InvalidDataException( "Incomplete LZO block" );
					return;
				}
				distance += far ? 16384 : 1;
			}
			else
			{
				length = literals >= 4 ? 3 : 2;
				distance = 1 + (token >> 2) + (input.Byte() << 2) + (literals >= 4 ? 2048 : 0);
			}

			// A match can repeat its own prefix. Span.CopyTo alone would use memmove semantics.
			var target = output.Slice( written, length );
			if ( distance == 1 ) target.Fill( output[written - 1] );
			else if ( distance >= length ) output.Slice( written - distance, length ).CopyTo( target );
			else
			{
				for ( int i = 0; i < length; i++ ) target[i] = output[written - distance + i];
			}
			written += length;

			literals = token & 3;
			input.Take( literals ).CopyTo( output[written..] );
			written += literals;
			token = input.Byte();
		}
	}
}
