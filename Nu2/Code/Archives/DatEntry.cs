using System;
using System.Text;

namespace Nu2;

// TCS v-3. See tt-oldera-tools/ttdat.py and the included MIT notice.
internal sealed record DatEntry( string Archive, long Offset, int Packed, int Size, byte Codec )
{
	const int MaxSize = 256 * 1024 * 1024;

	public byte[] Read( Stream stream )
	{
		stream.Position = Offset;
		var data = new byte[Packed];
		stream.ReadExactly( data );
		return Codec switch
		{
			0 when Packed == Size => data,
			2 => Lz2k.Decode( data, Size ),
			_ => throw new InvalidDataException( $"Invalid DAT codec or size at {Archive}:{Offset}" )
		};
	}

	public static Dictionary<string, DatEntry> Index( string archive, Stream stream )
	{
		using var header = new BinaryReader( stream, Encoding.UTF8, true );
		long start = header.ReadUInt32();
		int length = header.ReadInt32();
		if ( start < 8 || length is < 16 or > 16777216 || start + length > stream.Length )
			throw new InvalidDataException( "Invalid DAT index range" );

		stream.Position = start;
		using var reader = new BinaryReader( new MemoryStream( header.ReadBytes( length ) ) );
		int version = reader.ReadInt32();
		int count = reader.ReadInt32();
		if ( version != -3 || count is < 1 or >= 32768 || count > length / 20 )
			throw new InvalidDataException( $"Invalid DAT header {version}, {count} files" );

		var entries = new DatEntry[count];
		for ( int i = 0; i < count; i++ )
		{
			long offset = (long)reader.ReadUInt32() << 8;
			int packed = reader.ReadInt32();
			int size = reader.ReadInt32();
			int flags = reader.ReadInt32();
			offset |= (flags >> 8) & 255L;
			if ( offset >= 8 && packed is >= 0 and <= MaxSize && size is >= 0 and <= MaxSize && offset + packed <= start )
				entries[i] = new( archive, offset, packed, size, (byte)flags );
		}

		int nodes = reader.ReadInt32();
		if ( nodes <= count || nodes > 32768 ) throw new InvalidDataException( "Invalid DAT directory size" );
		var tree = new (short Next, short Previous, int Name)[nodes];
		for ( int i = 0; i < nodes; i++ )
			tree[i] = (reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt32());

		int bytes = reader.ReadInt32();
		if ( bytes < 1 || bytes > length - reader.BaseStream.Position - count * 4 )
			throw new InvalidDataException( "Invalid DAT strings" );
		var names = reader.ReadBytes( bytes );
		var lookup = new Dictionary<uint, DatEntry>();
		foreach ( var entry in entries ) lookup.Add( reader.ReadUInt32(), entry );

		var result = new Dictionary<string, DatEntry>( StringComparer.OrdinalIgnoreCase );
		var parents = new string[nodes];
		string directory = "";
		for ( int i = 1; i < nodes; i++ )
		{
			var (next, previous, name) = tree[i];
			if ( previous < 0 || previous >= i || next >= nodes || (uint)name >= bytes )
				throw new InvalidDataException( "Invalid DAT node" );
			int end = Array.IndexOf( names, (byte)0, name, Math.Min( 512, bytes - name ) );
			if ( end <= name ) throw new InvalidDataException( "Invalid DAT name" );
			parents[i] = previous == 0 ? directory : parents[previous];
			string path = parents[i] + Encoding.Latin1.GetString( names, name, end - name );
			if ( path.Length > 1024 ) throw new InvalidDataException( "DAT path too long" );
			if ( next > 0 )
			{
				directory = path + "\\";
				continue;
			}

			uint hash = 0x811c9dc5;
			foreach ( char c in path.ToUpperInvariant() ) hash = unchecked((hash ^ c) * 0x199933);
			if ( lookup.TryGetValue( hash, out var file ) && file != null )
				result[path.Replace( '\\', '/' ).ToLowerInvariant()] = file;
		}
		return result;
	}
}
