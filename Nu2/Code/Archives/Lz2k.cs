using System;

namespace Nu2;

// MSB-first LZH blocks. The 8 KiB history continues across chunk boundaries.
// Format reference: tt-oldera-tools/lz2k.py (MIT notice in project directory).
internal sealed class Lz2k( byte[] data )
{
	int bit;
	int limit;

	int Bits( int count )
	{
		if ( bit + count > limit ) throw new InvalidDataException( "Truncated LZ2K block" );
		int value = 0;
		while ( count > 0 )
		{
			int available = 8 - (bit & 7);
			int take = Math.Min( available, count );
			value = (value << take) | ((data[bit >> 3] >> (available - take)) & ((1 << take) - 1));
			bit += take;
			count -= take;
		}
		return value;
	}

	// Canonical codes grouped by length. A zero-length tree encodes a constant.
	sealed class Tree( int size )
	{
		public readonly int[] Counts = new int[17];
		public readonly int[] Symbols = new int[size];
		public int Constant = -1;
	}

	int Symbol( Tree tree )
	{
		if ( tree.Constant >= 0 ) return tree.Constant;
		int index = 0, code = 0;
		for ( int length = 1; length <= 16; length++ )
		{
			code = code * 2 + Bits( 1 );
			int count = tree.Counts[length];
			if ( code < count ) return tree.Symbols[index + code];
			code -= count;
			index += count;
		}
		throw new InvalidDataException( "Invalid LZ2K code" );
	}

	Tree ReadTree( int size, int width, Tree lengths = null )
	{
		var tree = new Tree( size );
		int n = Bits( width );
		if ( n == 0 )
		{
			tree.Constant = Bits( width );
			if ( tree.Constant >= size ) throw new InvalidDataException( "Invalid constant" );
			return tree;
		}

		if ( n > size ) throw new InvalidDataException( "Invalid tree size" );
		var codes = new byte[n];
		for ( int i = 0; i < n; )
		{
			int length;
			if ( lengths == null )
			{
				length = Bits( 3 );
				if ( length == 7 )
					while ( Bits( 1 ) != 0 && length <= 16 ) length++;
			}
			else
			{
				int token = Symbol( lengths );
				if ( token <= 2 )
				{
					i += token switch { 0 => 1, 1 => Bits( 4 ) + 3, _ => Bits( 9 ) + 20 };
					continue;
				}
				length = token - 2;
			}
			if ( length > 16 ) throw new InvalidDataException( "Invalid code length" );
			codes[i++] = (byte)length;
			if ( size == 19 && i == 3 ) i += Bits( 2 );
		}

		int index = 0;
		for ( int length = 1; length <= 16; length++ )
			for ( int i = 0; i < n; i++ )
				if ( codes[i] == length )
				{
					tree.Counts[length]++;
					tree.Symbols[index++] = i;
				}
		return tree;
	}

	void Inflate( byte[] output, int pos, int end )
	{
		while ( pos < end )
		{
			int count = Bits( 16 );
			if ( count == 0 ) throw new InvalidDataException( "Empty LZ2K block" );
			var literals = ReadTree( 510, 9, ReadTree( 19, 5 ) );
			var distances = ReadTree( 14, 4 );
			while ( count-- > 0 && pos < end )
			{
				int token = Symbol( literals );
				if ( token < 256 )
				{
					output[pos++] = (byte)token;
					continue;
				}
				int distance = Symbol( distances );
				if ( distance > 1 ) distance = (1 << (distance - 1)) + Bits( distance - 1 );
				int source = pos - distance - 1;
				for ( int i = 0; i < token - 253 && pos < end; i++, source++ )
					output[pos++] = source < 0 ? (byte)0 : output[source];
			}
		}
	}

	public static byte[] Decode( byte[] data, int size )
	{
		if ( size is < 0 or > 268435456 ) throw new InvalidDataException( "Invalid decoded size" );
		var output = new byte[size];
		var bits = new Lz2k( data );
		int pos = 0;
		for ( int p = 0; p < data.Length; )
		{
			if ( data.Length - p < 12 || BitConverter.ToUInt32( data, p ) != 0x4b325a4c )
				throw new InvalidDataException( "Invalid LZ2K chunk" );
			int raw = BitConverter.ToInt32( data, p + 4 );
			int packed = BitConverter.ToInt32( data, p + 8 );
			p += 12;
			if ( packed <= 0 || raw <= 0 || packed > data.Length - p || raw > size - pos )
				throw new InvalidDataException( "Invalid LZ2K range" );
			bits.bit = checked(p * 8);
			bits.limit = checked((p + packed) * 8);
			if ( raw == packed ) Array.Copy( data, p, output, pos, raw );
			else bits.Inflate( output, pos, pos + raw );
			pos += raw;
			p += packed;
		}
		if ( pos != size ) throw new InvalidDataException( "Short LZ2K output" );
		return output;
	}
}
