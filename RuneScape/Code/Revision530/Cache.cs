global using System.Collections.Generic;
global using System.Linq;
using System.IO.Compression;

using System.Buffers.Binary;
namespace RuneScape;

// Big-endian revision 530 values, including signed "smart" deltas.
internal sealed class Buffer530( byte[] bytes, int offset = 0 )
{
	int cursor = offset;
	public int Remaining => bytes.Length - cursor;
	public int Byte() => bytes[cursor++];
	public int Short() => Byte() << 8 | Byte();
	public int Int() => Short() << 16 | Short();
	public string Text()
	{
		int start = cursor;
		while ( Byte() != 0 ) { }
		return System.Text.Encoding.Latin1.GetString( bytes, start, cursor - start - 1 );
	}
	public int Peek => bytes[cursor];
	public int UnsignedSmart() => Peek < 128 ? Byte() : Short() - 32768;
	public int Smart() => bytes[cursor] < 128 ? Byte() - 64 : Short() - 49152;
	public byte[] Take( int length )
	{
		var result = bytes.AsSpan( cursor, length ).ToArray();
		cursor += length;
		return result;
	}
	public void Skip( int length )
	{
		if ( length < 0 || length > Remaining ) throw new EndOfStreamException();
		cursor += length;
	}
	public int[] Shorts( int count, bool delta = false )
	{
		var result = new int[count];
		for ( int i = 0; i < count; i++ )
			result[i] = Short() + (delta && i > 0 ? result[i - 1] : 0);
		return result;
	}
}

// One reader per resource load. Only retain the reference tables and split
// archives needed while constructing that resource.
internal sealed class Cache530( BaseFileSystem fs, bool music = false )
{
	const string Root = "mounts/RuneScape/Assets/2009scape/";
	const string Prefix = Root + "cache/main_file_cache.";
	const string ConfigPath = Root + "configs/npc_configs.json";
	public Stream Configs( string name = "npc_configs" ) => fs.OpenRead( Root + $"configs/{name}.json" );
	readonly Dictionary<int, Dictionary<int, int[]>> tables = new();
	readonly Dictionary<(int, int), Dictionary<int, byte[]>> archives = new();

	public static bool Available( BaseFileSystem fs ) => fs != null && fs.FileExists( ConfigPath ) && fs.FileExists( Root + "configs/door_configs.json" ) && fs.FileExists( Root + "configs/xteas.json" ) && fs.FileExists( Root + "configs/item_configs.json" ) && fs.FileExists( Root + "configs/npc_spawns.json" ) && fs.FileExists( Prefix + "dat2" )
		&& new[] { 0, 1, 2, 3, 4, 5, 7, 8, 9, 12, 16, 18, 19, 20, 23, 26, 255 }.All( i => fs.FileExists( Prefix + "idx" + i ) );

	public byte[] Group( int index, int group, int[] key = null )
	{
		string prefix = music && fs.FileExists(Root+"music/main_file_cache.dat2") ? Root+"music/main_file_cache." : Prefix;
		using var table = fs.OpenRead( prefix + "idx" + index );
		var header = new byte[8];
		table.Position = group * 6L;
		table.ReadExactly( header, 0, 6 );
		int Triple( int i ) => header[i] << 16 | header[i+1] << 8 | header[i+2];
		int length = Triple( 0 ), sector = Triple( 3 );
		if ( length < 5 ) throw new InvalidDataException( $"Missing group {index}/{group}" );
		using var data = fs.OpenRead( prefix + "dat2" );
		var packed = new byte[length];
		for ( int offset = 0; offset < length; offset += 512 )
		{
			data.Position = sector * 520L;
			data.ReadExactly( header );
			if ( sector == 0 || (header[0] << 8 | header[1]) != group ||
				(header[2] << 8 | header[3]) != offset / 512 || header[7] != index )
				throw new InvalidDataException( $"Broken sector chain {index}/{group} at {sector}" );
			sector = Triple( 4 );
			data.ReadExactly( packed, offset, Math.Min( 512, length - offset ) );
		}

		// The JS5 container's first five bytes and trailing revision are plaintext.
		if ( key is { Length: 4 } && key.Any( k => k != 0 ) )
		{
			var dataBytes = packed.AsSpan( 5, packed.Length - 7 );
			for ( int i = 0; i + 8 <= dataBytes.Length; i += 8 )
			{
				var block = dataBytes.Slice( i, 8 );
				uint a = BinaryPrimitives.ReadUInt32BigEndian( block );
				uint b = BinaryPrimitives.ReadUInt32BigEndian( block[4..] );
				unchecked
				{
					uint sum = 0xc6ef3720;
					for ( int round = 0; round < 32; round++ )
					{
						b -= ((a << 4 ^ a >> 5) + a) ^ (sum + (uint)key[sum >> 11 & 3]);
						sum -= 0x9e3779b9;
						a -= ((b << 4 ^ b >> 5) + b) ^ (sum + (uint)key[sum & 3]);
					}
				}
				BinaryPrimitives.WriteUInt32BigEndian( block, a );
				BinaryPrimitives.WriteUInt32BigEndian( block[4..], b );
			}
		}
		var input = new Buffer530( packed );
		int codec = input.Byte(), size = input.Int();
		if ( codec == 0 ) return input.Take( size );
		int expanded = input.Int();
		if ( expanded is < 0 or > 33554432 || size < 0 || size > input.Remaining )
			throw new InvalidDataException( "Invalid JS5 container length" );
#if !RS_TEST
		// Verify the complete source bytes before accepting a previous map decode.
		// Each group keeps one file, overwritten when the source changes.
		if ( index==5 && codec is 1 or 2 )
			return RegionCache.Read(group,packed,expanded,Decode);
#endif
		return Decode();
		byte[] Decode()
		{
			var result = new byte[expanded];
			if ( codec == 1 )
			{
				// JS5 strips the BZh1 header. Reuse the four bytes before the payload.
				"BZh1"u8.CopyTo( packed.AsSpan( 5 ) );
				using var source = new MemoryStream( packed, 5, size + 4, false );
				using var output = new MemoryStream( result, true );
				BZip2Decoder.Decompress( source, output );
				if ( output.Position != expanded ) throw new InvalidDataException( "Truncated BZip2 group" );
			}
			else if ( codec == 2 )
			{
				using var source = new MemoryStream( packed, 9, size, false );
				using var gzip = new GZipStream( source, CompressionMode.Decompress );
				gzip.ReadExactly( result );
				if ( gzip.ReadByte() != -1 ) throw new InvalidDataException( "Oversized gzip group" );
			}
			else throw new InvalidDataException( $"Unknown JS5 codec {codec}" );
			return result;
		}
	}

	readonly Dictionary<int,int> names = new();
	public int Region( string name )
	{
		Table( 5 );
		int hash = 0;
		foreach ( char c in name ) hash = unchecked( hash * 31 + c );
		return names.GetValueOrDefault( hash, -1 );
	}

	public Dictionary<int, int[]> Table( int index )
	{
		if ( !tables.TryGetValue( index, out var table ) )
		{
			var r = new Buffer530( Group( 255, index ) );
			int version = r.Byte();
			if ( version is < 5 or > 6 ) throw new InvalidDataException( "Unsupported reference table" );
			if ( version == 6 ) r.Skip( 4 );
			int flags = r.Byte(), count = r.Short();
			var ids = r.Shorts( count, true );
			if ( (flags & 1) != 0 )
			{
				if ( index == 5 ) foreach ( int id in ids ) names[r.Int()] = id;
				else r.Skip( 4 * count );
			}
			r.Skip( count * (8 + (flags & 2) * 32) );
			var sizes = r.Shorts( count );
			table = new();
			for ( int i = 0; i < count; i++ ) table.Add( ids[i], r.Shorts( sizes[i], true ) );
			tables.Add( index, table );
		}
		return table;
	}

	public Buffer530 File( int index, int group, int file )
	{
		if ( !archives.TryGetValue( (index, group), out var files ) )
		{
			var ids = Table( index )[group];
			var data = Group( index, group );
			files = new();
			if ( ids.Length == 1 ) files.Add( ids[0], data );
			else
			{
				// The trailing stripe table holds signed differences in file lengths.
				int stripes = data[^1], end = data.Length - 1 - 4 * ids.Length * stripes;
				var sizes = new Buffer530( data, end );
				var parts = ids.Select( _ => new MemoryStream() ).ToArray();
				int pos = 0;
				for ( int s = 0; s < stripes; s++ )
				{
					int length = 0;
					foreach ( var part in parts )
					{
						length += sizes.Int();
						if ( length < 0 || length > end - pos ) throw new InvalidDataException( "Invalid JS5 stripe" );
						part.Write( data, pos, length );
						pos += length;
					}
				}
				if ( pos != end ) throw new InvalidDataException( "Incomplete JS5 archive" );
				for ( int i = 0; i < ids.Length; i++ ) files.Add( ids[i], parts[i].ToArray() );
			}
			archives.Add( (index, group), files );
		}
		return new Buffer530( files[file] );
	}
}
