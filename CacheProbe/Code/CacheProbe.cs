using Sandbox;
using Sandbox.Mounting;
using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;

public sealed class CacheProbe : BaseGameMount
{
    public override string Ident => "scapetest";
    public override string Title => "2009Scape cache probe";
    const string Prefix = "scapetest/cache/main_file_cache.";
    public string Report { get; private set; }

    protected override void Initialize( InitializeContext context )
    {
        IsInstalled = true;
        Report = $"Mounted filesystem present={FileSystem.Mounted != null}, probe available={IsInstalled}";
        Log.Info( Report );
    }

    static int U24( byte[] b, int i ) => b[i] << 16 | b[i+1] << 8 | b[i+2];

    string Probe( Stream data, int index )
    {
        using var table = FileSystem.Mounted.OpenRead( Prefix + "idx" + index );
        if ( table.Length % 6 != 0 || table.Length > 65536 * 6 ) throw new InvalidDataException( "Unexpected index size" );
        var entry = new byte[6];
        for ( int id = 0; table.Position < table.Length; id++ )
        {
            table.ReadExactly( entry );
            int size = U24( entry, 0 ), sector = U24( entry, 3 );
            if ( size <= 512 || size > 4194304 ) continue;
            var bytes = new byte[size];
            var header = new byte[8];
            int chunks = 0;
            for ( int pos = 0; pos < size; pos += 512 )
            {
                if ( sector == 0 || sector * 520L + 8 > data.Length ) throw new InvalidDataException( "Bad sector" );
                data.Position = sector * 520L;
                data.ReadExactly( header );
                if ( (header[0] << 8 | header[1]) != id || (header[2] << 8 | header[3]) != chunks || header[7] != index )
                    throw new InvalidDataException( "Sector chain mismatch" );
                sector = U24( header, 4 );
                data.ReadExactly( bytes, pos, Math.Min( 512, size - pos ) );
                chunks++;
            }
            uint crc = uint.MaxValue;
            foreach ( byte b in bytes )
            {
                crc ^= b;
                for ( int bit = 0; bit < 8; bit++ ) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
            }
            string result = $"idx{index} group={id} bytes={size} sectors={chunks} crc32={~crc:x8}";
            if ( bytes[0] == 2 )
            {
                int compressed = bytes[1] << 24 | U24( bytes, 2 );
                int length = bytes[5] << 24 | U24( bytes, 6 );
                if ( length is < 1 or > 4194304 || compressed <= 0 || compressed > size - 9 ) throw new InvalidDataException( "Bad container" );
                using var gzip = new GZipStream( new MemoryStream( bytes, 9, compressed ), CompressionMode.Decompress );
                gzip.ReadExactly( new byte[length] );
                if ( gzip.ReadByte() != -1 ) throw new InvalidDataException( "Unexpected decompressed size" );
                result += $" gzip={length}";
            }
            return result;
        }
        throw new InvalidDataException( $"No multi-sector group in idx{index}" );
    }

    protected override Task Mount( MountContext context )
    {
        using var data = FileSystem.Mounted.OpenRead( Prefix + "dat2" );
        Report = $"dat2={data.Length}";
        foreach ( int index in new[] { 255, 7, 5 } )
        {
            string result = Probe( data, index );
            Report += " | " + result;
            Log.Info( result );
        }
        IsMounted = true;
        return Task.CompletedTask;
    }

    protected override void Shutdown() { }
}
