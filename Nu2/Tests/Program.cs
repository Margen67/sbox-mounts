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
Check( BinaryData.World( new Vector3( 1, 2, 3 ) ) == new Vector3( 160, 480, 320 ), "Coordinate axes" );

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
BitConverter.GetBytes( 1f ).CopyTo( rtl, 4 + 60 );
BitConverter.GetBytes( 3f ).CopyTo( rtl, 4 + 64 );
BitConverter.GetBytes( 0.75f ).CopyTo( rtl, 4 + 108 );
var light = new LightFile( rtl ).Read().Single();
Check( light.Position.z == 320 && light.Color.x == 0.375f && light.Range == 480 && light.Inner == 160, "RTL point light" );
Reject( () => new LightFile( rtl[..^1] ).Read().ToArray() );
Check( SceneData.Cutout( 0x3e56202a ) == 124f / 255 && SceneData.Cutout( 0x2056201a ) == 64f / 255, "Gungan alpha reference" );
Check( SceneData.Cutout( 0x3e160021 ) == 0, "Door comparison" );
var wall = new byte[88];
wall[0] = 18;
BitConverter.GetBytes( 0x12345678 ).CopyTo( wall, 4 );
wall[8] = 2;
BitConverter.GetBytes( 1f ).CopyTo( wall, 24 );
wall[36] = 1;
wall[40] = 16;
wall[56] = 2;
var sides = new Nu2.Terrain( wall, null ).Indices;
Check( sides.SequenceEqual( new[] { 0, 1, 2, 0, 2, 1, 2, 1, 3, 2, 3, 1 } ), "Two-sided wall" );
var filtered = SceneData.Downsample( [255, 0, 0, 255, 0, 0, 255, 255, 0, 255, 0, 0, 0, 255, 0, 0], 2, 2, true );
Check( filtered.SequenceEqual( new byte[] { 128, 0, 128, 128 } ), "Alpha-weighted mip filter" );
var quarter = SceneData.Pose.FromAngles( default, 0, 16384, 0 );
Check( quarter.Rotate( new Vector3( 0, 0, 1 ) ).x > 0.999f, "GIZ quarter turn" );
Reject( () => new Gizmos( [1, 0, 0, 0, 6, 0, 0, 0] ).Read() );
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
	var stem = name.EndsWith( "_pc.gsc" ) ? name[..^7] : name[..^4];
	Dictionary<string, List<SceneData.Pose>> props = null;
	if ( index.ContainsKey( stem + ".giz" ) )
	{
		try { props = new Gizmos( Read( stem + ".giz" ) ).Read(); }
		catch ( InvalidDataException e ) { Console.WriteLine( $"{stem} {e.Message}" ); }
	}
	var payload = Read( name );
	var scene = new SceneData( payload, props );
	int ObjectsWithTriangles( int triangles, bool placed = true ) => scene.Draws.Where( d => !placed || d.Matrix < 0 ).GroupBy( d => d.Matrix )
		.Count( group => group.Sum( d => BitConverter.ToInt32( payload, d.Mesh + 4 ) ) == triangles );
	var terrain = index.ContainsKey( stem + ".ter" ) ? new Nu2.Terrain( Read( stem + ".ter" ), scene ) : null;
	var batches = scene.Geometry( terrain );
	if ( !batches.Values.Any( b => b.Indices.Count > 0 ) ) System.Threading.Interlocked.Increment( ref empty );
	if ( !name.StartsWith( "levels/" ) || terrain == null )
	{
		System.Threading.Interlocked.Increment( ref models );
		return;
	}

	System.Threading.Interlocked.Increment( ref scenes );
	if ( stem == "levels/episode_i/gungan/gungan_a/gungan_a" )
	{
		Check( batches.Keys.Count( m => SceneData.Cutout( BitConverter.ToInt32( payload, m + 64 ) ) > 0 ) == 16, "Gungan cutouts" );
	}
	if ( stem == "levels/episode_ii/pursuit/pursuit_a/pursuit_a" )
	{
		Check( scene.Levels( 143 ) == 1 && scene.Pixels( 143, out int w, out int h ).Length == 4194304
			&& w == 1024 && h == 1024, "Pursuit single-level DDS" );
	}
	if ( stem == "levels/bonus2/lego_city/lego_city" )
	{
		Check( props["Lrg_Tree_"].Count == 52 && props["Sml_Tree_"].Count == 25, "LEGO City trees" );
		Check( ObjectsWithTriangles( 643, false ) == 59, "LEGO City flower high LOD" );
		Check( props["lamp_"].Count == 18 && scene.InstanceCount == 225, "LEGO City lamp placements" );
		Check( ObjectsWithTriangles( 2494 ) == 52 && ObjectsWithTriangles( 1478 ) == 25, "LEGO City tree high LOD" );
	}
	if ( stem != "levels/map/map/map" ) return;
	SceneData.Batch Batch( int id ) => batches.Single( pair => BitConverter.ToInt32( payload, pair.Key + 56 ) == id ).Value;
	Check( Batch( 137 ).Indices.Count == 756 && Batch( 138 ).Indices.Count == 0 && Batch( 215 ).Indices.Count == 0,
		"Opaque episode shutters retain their base triangles" );
	Check( Batch( 168 ).Indices.Count > 0 && Batch( 169 ).Indices.Count == 0 && Batch( 216 ).Indices.Count == 0 &&
		BitConverter.ToInt32( payload, Batch( 168 ).Overlay + 56 ) == 216 &&
		Batch( 168 ).Vertices.Any( v => v.TexCoord1.z is > 0 and < 1 ), "Layered wall drawn once with original weights" );
	var tank = Batch( 310 );
	Check( tank.Vertices.Any( v => v.Color.b == 127 && v.Color.r == 50 && v.Color.a == 76 ), "Blue tank glass" );
	Check( scene.Levels( 58 ) == 10 && scene.Levels( 59 ) == 10, "Supplied door mips" );
	for ( int i = 0; i < scene.Levels( 58 ); i++ )
	{
		var surface = scene.Pixels( 58, out int w, out int h, i );
		Check( w == (512 >> i) && h == w && surface.Length == w * h * 4, "Door surface mip" );
	}
	Check( props["chair_01"].Count == 101 && props["glass1"].Count == 21, "Cantina furniture" );
	Check( ObjectsWithTriangles( 216 ) >= 101, "Cantina chair high LOD" );
	Check( scene.InstanceCount == 196, "Cantina placements" );
	Console.WriteLine( $"{stem}: {scene.InstanceCount} props, {terrain.Indices.Count / 3} triangles" );
	Check( scene.MeshCount == 1847 && scene.Textures.Count == 303, "Cantina NU20" );
	Check( terrain.Indices.Count > 25962 * 3 && scene.Splines.ContainsKey( "start" ), "Cantina TER/start" );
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
