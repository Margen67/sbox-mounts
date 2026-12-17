using System;

namespace Nu2;

internal sealed partial class SceneData
{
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

	Texture Image( int id, bool color )
	{
		var (offset, size) = Textures[id];
		int count = Levels( id );
		int type = Int( offset + 84 );
		if ( type is not (0x31545844 or 0x33545844 or 0x35545844) )
			return TextureLoader.FromDds( Data.AsSpan( offset, size ) );
		int width = Int( offset + 16 ), height = Int( offset + 12 );
		if ( width is < 1 or > 16384 || height is < 1 or > 16384 ) throw new InvalidDataException( "Invalid DDS dimensions" );
		if ( count == 1 && Pixels( id, out _, out _ ) is { } pixels )
			return FilterSingleLevel( pixels, width, height, color );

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

	static Texture LightTable( LightFile.Source[] lights )
	{
		if ( lights.Length == 0 ) return Texture.Black;
		using var data = new MemoryStream();
		using var writer = new BinaryWriter( data );
		foreach ( var light in lights )
		{
			bool distant = light.Kind is LightFile.Type.Camera or LightFile.Type.Directional;
			var vector = distant ? light.Direction : light.Position;
			writer.Write( vector.x );
			writer.Write( vector.y );
			writer.Write( vector.z );
			writer.Write( distant ? 0f : light.Range );
			writer.Write( light.Color.x );
			writer.Write( light.Color.y );
			writer.Write( light.Color.z );
			writer.Write( light.Kind == LightFile.Type.Ambient ? -1f : distant ? 0f : light.Inner );
		}
		return Texture.Create( 2, lights.Length, ImageFormat.RGBA32323232F ).WithData( data.ToArray() ).Finish();
	}

	internal Model Build( string path, Terrain terrain, LightFile.Source[] lights = null )
	{
		var builder = Model.Builder.WithName( path );
		var images = new Dictionary<(int, bool), Texture>();
		bool Available( int id ) => Levels( id ) > 0 && (Int( Textures[id].Offset + 112 ) & 0xfe00) == 0;
		Texture ReadImage( int id, bool color )
		{
			if ( !Available( id ) ) return Texture.White;
			if ( images.TryGetValue( (id, color), out var cached ) ) return cached;
			return images[(id, color)] = Image( id, color );
		}

		lights ??= [];
		var table = LightTable( lights );
		var batches = Geometry( terrain );
		if ( !batches.Values.Any( b => b.Indices.Count > 0 ) ) throw new InvalidDataException( $"{path} has no drawable geometry" );
		foreach ( var (mat, batch) in batches )
		{
			if ( batch.Indices.Count == 0 ) continue;
			int id = Short( mat + 0x74 ), normal = Int( mat + 0x100 ), specular = Int( mat + 0xfc );
			int shader = Int( mat + 0x26c ), alpha = Int( mat + 64 );
			int flags = 0;
			if ( (shader & 1) != 0 && Available( normal ) && (Int( mat + 0x1f0 ) & 0x30) != 0 )
			{
				flags |= 1;
				if ( Int( Textures[normal].Offset + 84 ) == 0x35545844 ) flags |= 2;
			}
			if ( (shader & 0x1000) != 0 || lights.Length == 0 ) flags |= 4;
			if ( (shader & 8) != 0 && ((shader & 0x1000) == 0 || shader < 0) )
			{
				flags |= 8;
				if ( Available( specular ) ) flags |= 16;
			}
			var material = Material.Create( $"{path}_{mat}", "shaders/nu2/world.shader" );
			material.Set( "g_tDiffuse", ReadImage( id, true ) );
			if ( (flags & 1) != 0 ) material.Set( "g_tBump", ReadImage( normal, false ) );
			if ( (flags & 16) != 0 ) material.Set( "g_tSpecular", ReadImage( specular, false ) );
			if ( batch.Overlay != 0 )
			{
				flags |= (Int( batch.Overlay + 64 ) & 15) == 2 ? 64 : 32;
				material.Set( "g_tOverlay", ReadImage( Short( batch.Overlay + 116 ), true ) );
			}
			material.Set( "g_tLights", table );
			material.Set( "g_nLightCount", lights.Length );
			material.Set( "g_nFlags", flags );
			var tint = new Vector4( Data[mat + 200], Data[mat + 201], Data[mat + 202], Data[mat + 203] ) / 255f;
			material.Set( "g_vTint", tint );
			material.Set( "g_vSpecTint", new Vector3( Data[mat + 0x128], Data[mat + 0x129], Data[mat + 0x12a] ) / 255 );
			var cut = Cutout( alpha );
			material.Set( "g_vParams", new Vector4( cut, Float( mat + 0x130 ), Float( mat + 0x12c ), 0 ) );
			if ( cut > 0 ) material.SetFeature( "F_CUTOUT", 1 );
			int blend = alpha & 15;
			if ( blend == 2 || (blend == 1 && !OpaqueBase( mat, batch )) ) material.SetFeature( "F_BLENDING", blend );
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
