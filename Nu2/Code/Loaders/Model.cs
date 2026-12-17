using System;

namespace Nu2;

internal sealed partial class SceneData
{
	// Standard packs the tangent-space normal and surface roughness into one texture.
	static readonly Texture FlatNormal = Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 190, 190 } ).Finish();

	static Texture Upload( int width, int height, List<byte[]> levels, ImageFormat format = ImageFormat.RGBA8888 )
	{
		return Texture.Create( width, height, format ).WithMipSource( levels.Count, request =>
		{
			foreach ( var mip in request.Mips ) levels[mip.Level].AsSpan().CopyTo( mip.Data );
		} ).Finish();
	}

	static Texture FilterSingleLevel( byte[] top, int width, int height, bool color )
	{
		var levels = new List<byte[]> { top };
		int w = width, h = height;
		while ( w > 1 || h > 1 )
		{
			levels.Add( Downsample( levels[^1], w, h, color ) );
			w = Math.Max( 1, w / 2 );
			h = Math.Max( 1, h / 2 );
		}
		return Upload( width, height, levels );
	}

	Texture Diffuse( int id )
	{
		var (offset, size) = Textures[id];
		int count = Levels( id );
		int type = Int( offset + 84 );
		if ( type is not (0x31545844 or 0x33545844 or 0x35545844) )
			return TextureLoader.FromDds( Data.AsSpan( offset, size ) );
		int width = Int( offset + 16 ), height = Int( offset + 12 );
		if ( width is < 1 or > 16384 || height is < 1 or > 16384 ) throw new InvalidDataException( "Invalid DDS dimensions" );
		if ( count == 1 && Pixels( id, out _, out _ ) is { } pixels )
			return FilterSingleLevel( pixels, width, height, true );

		// The generic DDS loader exposes only the base on some builds.
		// Supply the original compressed blocks, including partial chains.
		var format = type switch { 0x31545844 => ImageFormat.DXT1, 0x33545844 => ImageFormat.DXT3, _ => ImageFormat.DXT5 };
		var levels = new List<byte[]>();
		int pos = 128;
		for ( int i = 0; i < count; i++ )
		{
			int w = Math.Max( 1, width >> i ), h = Math.Max( 1, height >> i );
			int bytes = ((w + 3) / 4) * ((h + 3) / 4) * (type == 0x31545844 ? 8 : 16);
			if ( bytes > size - pos ) throw new InvalidDataException( "Truncated DDS level" );
			levels.Add( Data.AsSpan( offset + pos, bytes ).ToArray() );
			pos += bytes;
			if ( w == 1 && h == 1 ) break;
		}
		return Upload( width, height, levels, format );
	}

	Texture BuildSurface( int normal, int specular )
	{
		var top = Surface( normal, specular, out int w, out int h );
		if ( top == null ) return FlatNormal;
		int count = Math.Max( Levels( normal ), Levels( specular ) );
		if ( count <= 1 ) return FilterSingleLevel( top, w, h, false );
		var levels = new List<byte[]> { top };
		for ( int i = 1; i < count && (w >> i > 0 || h >> i > 0); i++ )
		{
			var mip = Surface( normal, specular, out int mw, out int mh, i );
			if ( mip == null || mw != Math.Max( 1, w >> i ) || mh != Math.Max( 1, h >> i ) ) break;
			levels.Add( mip );
		}
		return Upload( w, h, levels );
	}

	internal Model Build( string path, Terrain terrain )
	{
		var builder = Model.Builder.WithName( path );
		var images = new Dictionary<int, Texture>();
		var surfaces = new Dictionary<(int, int), Texture>();
		var batches = Geometry( terrain );
		if ( !batches.Values.Any( b => b.Indices.Count > 0 ) ) throw new InvalidDataException( $"{path} has no drawable geometry" );
		foreach ( var (mat, batch) in batches )
		{
			if ( batch.Indices.Count == 0 ) continue;
			int id = Short( mat + 0x74 );
			var material = Material.Create( $"{path}_{mat}", "shaders/standard.shader" );
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
			int normal = Int( mat + 0x100 ), specular = Int( mat + 0xfc );
			if ( !surfaces.TryGetValue( (normal, specular), out var surface ) )
				surfaces[(normal, specular)] = surface = BuildSurface( normal, specular );
			material.Set( "g_tNormal", surface );
			material.Set( "g_tAmbientOcclusion", Texture.White );
			int alpha = Int( mat + 0x40 );
			int blend = alpha & 15;
			// Flat LEGO pieces also use mode 1 with full material alpha. Keep
			// depth writes for those so back faces cannot overwrite the front.
			float opacity = Data[mat + 203] / 255f;
			if ( blend == 1 ) opacity *= Math.Min( 1, batch.Vertices.Average( v => v.Color.a / 127f ) );
			bool opaqueDxt = Levels( id ) > 0 && Int( Textures[id].Offset + 84 ) == 0x31545844
				&& (Int( Textures[id].Offset + 80 ) & 1) == 0;
			if ( NeedsBlending( blend, opaqueDxt ? ushort.MaxValue : id, opacity ) )
			{
				material.SetFeature( "F_TRANSLUCENT", 1 );
				if ( blend == 2 )
				{
					// Black contributes nothing to a glow. Approximate the vertex
					// fade per batch as Standard only exposes an opacity scale.
					material.SetFeature( "F_ADDITIVE_BLEND", 1 );
					opacity *= batch.Vertices.Average( v => v.Color.a / 255f );
				}
				material.Set( "g_flOpacityScale", opacity );
			}
			else if ( ((alpha >> 20) & 255) == 5 ) material.SetFeature( "F_ALPHA_TEST", 1 );
			if ( id < Textures.Count && Textures[id].Size > 0 && (Int( Textures[id].Offset + 112 ) & 0xfe00) == 0 )
			{
				if ( !images.TryGetValue( id, out var texture ) )
				{
					try
					{
						texture = Diffuse( id );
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
				var tint = new Vector3( Data[mat + 200], Data[mat + 201], Data[mat + 202] ) / 255;
				if ( (Int( mat + 0x1f0 ) & 256) != 0 )
				{
					var sum = Vector3.Zero;
					foreach ( var v in batch.Vertices ) sum += new Vector3( v.Color.r, v.Color.g, v.Color.b );
					tint *= (sum / (127f * batch.Vertices.Count)).Clamp( 0, 1 );
				}
				if ( Levels( Int( mat + 0x104 ) ) > 0 && Levels( Int( mat + 0x108 ) ) > 0 )
				{
					// Reflective LEGO pieces store a dark base under the environment pass.
					float reflectivity = Math.Clamp( Float( mat + 0x12c ), 0, 1 );
					material.Set( "g_flMetalness", reflectivity * 0.7f );
					material.Set( "g_flRoughnessScaleFactor", 2f );
					tint /= Math.Max( 0.01f, Math.Max( tint.x, Math.Max( tint.y, tint.z ) ) );
					tint = new( MathF.Sqrt( tint.x ), MathF.Sqrt( tint.y ), MathF.Sqrt( tint.z ) );
				}
				material.Set( "g_vColorTint", tint );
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
