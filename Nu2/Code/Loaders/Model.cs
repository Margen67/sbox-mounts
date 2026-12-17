using System;

namespace Nu2;

internal sealed partial class SceneData
{
	// Standard packs the tangent-space normal and surface roughness into one texture.
	static readonly Texture FlatNormal = Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 190, 190 } ).Finish();

	internal Model Build( string path, Terrain terrain )
	{
		var builder = Model.Builder.WithName( path );
		var images = new Dictionary<int, Texture>();
		var batches = Geometry();
		if ( !batches.Values.Any( b => b.Indices.Count > 0 ) ) throw new InvalidDataException( $"{path} has no drawable geometry" );
		foreach ( var (mat, batch) in batches )
		{
			if ( batch.Indices.Count == 0 ) continue;
			int id = Short( mat + 0x74 );
			var material = Material.Create( $"{path}_{mat}", "shaders/standard.shader" );
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
			material.Set( "g_tNormal", FlatNormal );
			material.Set( "g_tAmbientOcclusion", Texture.White );
			int alpha = Int( mat + 0x40 );
			if ( (alpha & 15) is 1 or 2 or 3 ) material.SetFeature( "F_TRANSLUCENT", 1 );
			else if ( ((alpha >> 20) & 255) == 5 ) material.SetFeature( "F_ALPHA_TEST", 1 );
			if ( id < Textures.Count && Textures[id].Size > 0 && (Int( Textures[id].Offset + 112 ) & 0xfe00) == 0 )
			{
				if ( !images.TryGetValue( id, out var texture ) )
				{
					var (offset, size) = Textures[id];
					try
					{
						texture = TextureLoader.FromDds( Data.AsSpan( offset, size ) );
					}
					catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException )
					{
						Log.Warning( $"{path} texture {id}: {e.Message}" );
						texture = Texture.White;
					}
					images[id] = texture;
				}
				material.Set( "g_tColor", texture );
			}
			else
			{
				material.Set( "g_tColor", Texture.White );
				material.Set( "g_vColorTint", new Vector3( Data[mat + 200], Data[mat + 201], Data[mat + 202] ) / 255 );
			}
			var mesh = new Mesh( material ) { Bounds = BBox.FromPoints( batch.Vertices.Select( v => v.Position ) ) };
			mesh.CreateVertexBuffer<Vertex>( batch.Vertices.Count, batch.Vertices.ToArray() );
			mesh.CreateIndexBuffer( batch.Indices.Count, batch.Indices.ToArray() );
			builder.AddMesh( mesh );
		}
		if ( terrain?.Indices.Count > 0 ) builder.AddCollisionMesh( terrain.Vertices, terrain.Indices );
		if ( terrain == null )
		{
			// Standalone props have no TER. Use a single convex hull for dynamic physics.
			var points = batches.Values.SelectMany( b => b.Vertices ).Select( v => v.Position ).Distinct().ToList();
			var size = BBox.FromPoints( points ).Size;
			if ( points.Count >= 4 && size.x > 0.01f && size.y > 0.01f && size.z > 0.01f ) builder.AddCollisionHull( points );
		}
		return builder.Create();
	}
}
