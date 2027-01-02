namespace UnrealEngine3.MondayNightCombat;

/// <summary>Forward-only BZip2 reader for the three BSDIFF40 streams used by MNC.
/// Based on the Huffman and inverse BWT decoder in GoldSrc.Nexon. Decode one
/// block at a time so a package delta doesn't need three more file-sized buffers.</summary>
internal sealed class BZipReader : IDisposable
{
	readonly Stream stream;
	long offset;
	readonly byte[] input = new byte[32768];
	readonly byte[] symbols = new byte[256];
	readonly byte[] selectors = new byte[18002];
	readonly int[] counts = new int[256];
	readonly Table[] tables = new Table[6];
	readonly PooledBuffer<int> workspace = new();
	readonly int capacity;

	int at, available, live;
	uint bits;
	int cursor, remaining, repeats, last, run;
	int group, left;
	Table table;

	sealed class Table
	{
		public readonly int[] Limits = new int[21];
		public readonly int[] Bases = new int[21];
		public readonly int[] Symbols = new int[258];
		public int Minimum;
	}

	public BZipReader( Stream stream, long offset )
	{
		this.stream = stream;
		this.offset = offset;
		if ( Bits( 24 ) != 0x425A68 ) throw new InvalidDataException( "Expected BZip2 data" );
		int size = Bits( 8 ) - '0';
		if ( size is < 1 or > 9 ) throw new InvalidDataException( "Invalid BZip2 block size" );
		capacity = size * 100000;
		for ( int i = 0; i < tables.Length; i++ ) tables[i] = new();
	}

	public void Dispose() => workspace.Dispose();

	int Bits( int count )
	{
		while ( live < count )
		{
			if ( at == available )
			{
				stream.Position = offset;
				available = stream.Read( input );
				offset += available;
				at = 0;
				if ( available == 0 ) throw new EndOfStreamException();
			}
			bits = (bits << 8) | input[at++];
			live += 8;
		}
		live -= count;
		return (int)(bits >> live) & ((1 << count) - 1);
	}

	void ReadTables( int alphabet )
	{
		int groups = Bits( 3 ), count = Bits( 15 );
		if ( groups is < 2 or > 6 || count < 1 || count > selectors.Length ) throw new InvalidDataException( "Invalid Huffman groups" );
		Span<byte> order = stackalloc byte[] { 0, 1, 2, 3, 4, 5 };
		for ( int i = 0; i < count; i++ )
		{
			int j = 0;
			while ( Bits( 1 ) != 0 ) j++;
			if ( j >= groups ) throw new InvalidDataException( "Invalid table selector" );
			byte first = order[j];
			order[..j].CopyTo( order[1..] );
			selectors[i] = order[0] = first;
		}

		Span<int> lengths = stackalloc int[258];
		for ( int i = 0; i < groups; i++ )
		{
			var t = tables[i];
			int length = Bits( 5 );
			t.Minimum = 20;
			for ( int j = 0; j < alphabet; j++ )
			{
				while ( Bits( 1 ) != 0 ) length += Bits( 1 ) == 0 ? 1 : -1;
				if ( length is < 1 or > 20 ) throw new InvalidDataException( "Invalid code length" );
				lengths[j] = length;
				t.Minimum = Math.Min( t.Minimum, length );
			}

			int code = 0, index = 0;
			for ( int len = t.Minimum; len <= 20; len++ )
			{
				t.Bases[len] = index - code;
				for ( int j = 0; j < alphabet; j++ )
				{
					if ( lengths[j] != len ) continue;
					t.Symbols[index++] = j;
					code++;
				}
				t.Limits[len] = code - 1;
				code <<= 1;
			}
		}
		group = left = 0;
	}

	int Symbol()
	{
		if ( left == 0 )
		{
			table = tables[selectors[group++]];
			left = 50;
		}
		left--;
		int length = table.Minimum;
		int code = Bits( length );
		while ( code > table.Limits[length] )
		{
			if ( ++length > 20 ) throw new InvalidDataException( "Invalid Huffman code" );
			code = (code << 1) | Bits( 1 );
		}
		return table.Symbols[table.Bases[length] + code];
	}

	void Block()
	{
		if ( Bits( 24 ) != 0x314159 || Bits( 24 ) != 0x265359 ) throw new InvalidDataException( "Missing BZip2 block" );
		Bits( 16 );
		Bits( 16 ); // Block CRC
		if ( Bits( 1 ) != 0 ) throw new InvalidDataException( "Randomized BZip2 block" );
		int origin = Bits( 24 );
		int mask = Bits( 16 ), used = 0;
		for ( int i = 0; i < 16; i++ )
		{
			if ( (mask & (0x8000 >> i)) == 0 ) continue;
			int set = Bits( 16 );
			for ( int j = 0; j < 16; j++ )
				if ( (set & (0x8000 >> j)) != 0 ) symbols[used++] = (byte)(i * 16 + j);
		}

		ReadTables( used + 2 );
		workspace.Rent( capacity );
		var data = workspace.Span;
		Array.Clear( counts );
		int size = 0, symbol = Symbol();
		while ( symbol != used + 1 )
		{
			if ( symbol < 2 )
			{
				int length = 0, weight = 1;
				do
				{
					length += (symbol + 1) * weight;
					if ( length > capacity - size ) throw new InvalidDataException( "Invalid MTF run" );
					weight *= 2;
					symbol = Symbol();
				} while ( symbol < 2 );
				data.Slice( size, length ).Fill( symbols[0] );
				size += length;
				counts[symbols[0]] += length;
				if ( symbol == used + 1 ) break;
			}
			int index = symbol - 1;
			byte value = symbols[index];
			symbols.AsSpan( 0, index ).CopyTo( symbols.AsSpan( 1 ) );
			data[size++] = symbols[0] = value;
			counts[value]++;
			symbol = Symbol();
		}

		// Pack the inverse permutation and byte in one word for the random-access walk.
		for ( int i = 0, sum = 0; i < counts.Length; i++ )
		{
			int count = counts[i];
			counts[i] = sum;
			sum += count;
		}
		for ( int i = 0; i < size; i++ ) data[counts[data[i] & 255]++] |= i << 8;
		if ( origin >= size ) throw new InvalidDataException( "Invalid BWT origin" );
		cursor = data[origin] >> 8;
		remaining = size;
		repeats = 0;
		last = -1;
	}

	public void Read( Span<byte> output )
	{
		var data = workspace.Span;
		int pos = 0;
		while ( pos < output.Length )
		{
			if ( run > 0 )
			{
				int length = Math.Min( run, output.Length - pos );
				output.Slice( pos, length ).Fill( (byte)last );
				run -= length;
				pos += length;
				continue;
			}
			if ( remaining == 0 )
			{
				Block();
				data = workspace.Span;
			}
			int word = data[cursor];
			cursor = word >> 8;
			remaining--;
			byte value = (byte)word;
			if ( repeats == 4 )
			{
				run = value;
				repeats = 0;
				continue;
			}
			output[pos++] = value;
			repeats = value == last ? repeats + 1 : 1;
			last = value;
		}
	}
}
