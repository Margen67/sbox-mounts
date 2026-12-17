using System;
using Nu2;

static void Check( bool condition, string message )
{
	if ( !condition ) throw new InvalidDataException( message );
}

static void Reject( Action action )
{
	try { action(); }
	catch ( InvalidDataException ) { return; }
	throw new Exception( "Accepted invalid input" );
}

// One stored chunk and a constant Huffman tree encoding three 'A' bytes.
byte[] stored = [76, 90, 50, 75, 3, 0, 0, 0, 3, 0, 0, 0, 1, 2, 3];
byte[] compressed = [76, 90, 50, 75, 3, 0, 0, 0, 7, 0, 0, 0, 0, 3, 0, 0, 4, 16, 0];
Check( Lz2k.Decode( stored, 3 ).SequenceEqual( new byte[] { 1, 2, 3 } ), "Stored chunk" );
Check( Lz2k.Decode( compressed, 3 ).SequenceEqual( "AAA"u8.ToArray() ), "Huffman chunk" );
Reject( () => Lz2k.Decode( stored[..^1], 3 ) );
Reject( () => Lz2k.Decode( compressed, 2 ) );
Reject( () => DatEntry.Index( "test", new MemoryStream( new byte[16] ) ) );
Check( BinaryData.World( new Vector3( 1, 2, 3 ) ) == new Vector3( 160, -480, 320 ), "Coordinate axes" );

using var archive = new MemoryStream();
using var writer = new BinaryWriter( archive );
writer.Write( 9 );
writer.Write( 54 );
writer.Write( (byte)42 );
foreach ( int word in new[] { -3, 1, 0, 1, 1, 8 << 8, 2, 0, 0, 0, 0, 2 } ) writer.Write( word );
writer.Write( (ushort)'A' );
writer.Write( unchecked((0x811c9dc5u ^ 'A') * 0x199933u) );
archive.Position = 0;
var files = DatEntry.Index( "test", archive );
Check( files["A"].Read( archive ).Single() == 42, "Hashed DAT lookup" );
// Version 5 has 128 slots. Leave all but one empty.
var rtl = new byte[4 + 128 * 140];
rtl[0] = 5;
rtl[4 + 88] = 2;
BitConverter.GetBytes( 2f ).CopyTo( rtl, 4 + 4 );
BitConverter.GetBytes( 0.5f ).CopyTo( rtl, 4 + 36 );
BitConverter.GetBytes( 3f ).CopyTo( rtl, 4 + 64 );
BitConverter.GetBytes( 0.75f ).CopyTo( rtl, 4 + 108 );
var light = new LightFile( rtl ).Read().Single();
Check( light.Position.z == 320 && light.Color.x == 0.375f && light.Range == 480, "RTL point light" );
Reject( () => new LightFile( rtl[..^1] ).Read().ToArray() );
Console.WriteLine( "Reader tests passed" );

if ( args.Length == 0 ) return;

var index = new Dictionary<string, DatEntry>( StringComparer.OrdinalIgnoreCase );
foreach ( var path in System.IO.Directory.GetFiles( args[0], "*.DAT" ) )
{
	using var stream = File.OpenRead( path );
	foreach ( var (name, file) in DatEntry.Index( path, stream ) ) index.Add( name, file );
}

byte[] Read( string name )
{
	var entry = index[name];
	using var stream = File.OpenRead( entry.Archive );
	return entry.Read( stream );
}

var lighting = index.Keys.Where( n => n.EndsWith( ".rtl" ) ).ToArray();
int lights = lighting.Sum( n => new LightFile( Read( n ) ).Read().Count() );
Console.WriteLine( $"{lighting.Length} RTL files, {lights} lights" );

int scenes = 0, models = 0, sounds = 0, empty = 0;
Parallel.ForEach( index.Keys, new ParallelOptions { MaxDegreeOfParallelism = 3 }, name =>
{
	if ( name.EndsWith( ".wav" ) )
	{
		var bytes = Read( name );
		Check( bytes.AsSpan( 0, 4 ).SequenceEqual( "RIFF"u8 ) && BitConverter.ToUInt16( bytes, 20 ) == 1, name );
		System.Threading.Interlocked.Increment( ref sounds );
		return;
	}
	if ( !name.EndsWith( ".gsc" ) && !name.EndsWith( ".ghg" ) ) return;
	var scene = new SceneData( Read( name ) );
	var batches = scene.Geometry();
	if ( !batches.Values.Any( b => b.Indices.Count > 0 ) ) System.Threading.Interlocked.Increment( ref empty );
	var stem = name.EndsWith( "_pc.gsc" ) ? name[..^7] : name[..^4];
	if ( !name.StartsWith( "levels/" ) || !index.ContainsKey( stem + ".ter" ) )
	{
		System.Threading.Interlocked.Increment( ref models );
		return;
	}
	var terrain = new Nu2.Terrain( Read( stem + ".ter" ) );
	System.Threading.Interlocked.Increment( ref scenes );
	if ( stem != "levels/map/map/map" ) return;
	Check( scene.MeshCount == 1847 && scene.Textures.Count == 303, "Cantina NU20" );
	Check( terrain.Indices.Count == 25962 * 3 && scene.Splines.ContainsKey( "start" ), "Cantina TER/start" );
	foreach ( var episode in new[] { "I", "II", "III", "IV", "V", "VI" } )
	{
		var outbound = scene.Splines["door_to_Episode_" + episode];
		var inbound = scene.Splines["Episode_" + episode + "_door_to_Map"];
		Check( outbound[4].Distance( inbound[0] ) < 250 && inbound[4].Distance( outbound[0] ) < 250, episode );
	}
} );

foreach ( var path in System.IO.Directory.GetFiles( Path.Combine( args[0], "Audio" ), "*.ogg", SearchOption.AllDirectories ) )
{
	using var stream = File.OpenRead( path );
	using var reader = new BinaryReader( stream );
	Check( reader.ReadUInt32() == 0x5367674f, path );
	sounds++;
}
Console.WriteLine( $"{index.Count} entries, {scenes} scenes, {models} models, {empty} without geometry, {sounds} sound headers" );
