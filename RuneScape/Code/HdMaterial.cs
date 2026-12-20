namespace RuneScape;

internal sealed class HdMaterial( Cache530 cache, Floors floors )
{
	public const int BlendBase = 65536;
	Texture water;
	readonly Dictionary<int,Texture> images = new();
	readonly Dictionary<(int,int,int,int),Material> ground = new();

	public Material Ground( (int,int,int,int) key )
	{
		if ( ground.TryGetValue(key,out var result) ) return result;
		int[] layers = [key.Item1,key.Item2,key.Item3,key.Item4];
		var mat = Get(layers[0]/65536-1).CreateCopy($"2009scape/floor_{ground.Count}.vmat");
		mat.SetFeature("F_TERRAIN",1);
		mat.SetFeature("F_ALPHA_TEST",0);
		for ( int i = 1; i < 4; i++ )
		{
			int texture = layers[i]/65536-1;
			Get(texture);
			mat.Set($"g_tLayer{i}",images[texture]);
		}
		float Scale( int i ) => 128f/Math.Max(1,layers[i]&65535);
		mat.Set("g_vScale",new Vector4(Scale(0),Scale(1),Scale(2),Scale(3)));
		return ground[key] = mat;
	}
	readonly HdTexture textures = new( cache,floors );
	readonly System.Collections.Concurrent.ConcurrentDictionary<int,(byte[] Pixels,Vector2 Scroll)> prepared = new();

	internal void Prepare( Cache530 reader,IEnumerable<int> ids )
	{
		// Dependency graphs have mutable scratch buffers. Only share finished images.
		var decoder = new HdTexture(reader,floors);
		foreach ( int id in ids.Distinct() )
		{
			if ( !floors.Sizes.ContainsKey(id) || prepared.ContainsKey(id) ) continue;
			try { prepared.TryAdd(id,(decoder.Read(id),decoder.Scroll[id])); }
			catch ( Exception e ) { Log.Warning($"Texture {id} prefetch: {e.Message}"); }
		}
	}
	readonly Dictionary<int,Material> materials = new();
	public Material Get( int id )
	{
		if ( materials.TryGetValue( id, out var result ) ) return result;
		if ( id >= BlendBase )
		{
			var fade = Get(id-BlendBase-1).CreateCopy($"2009scape/blend_{id}.vmat");
			fade.SetFeature("F_TRANSLUCENT",1);
			if ( id == BlendBase ) fade.SetFeature("F_ALPHA_TEST",0);
			return materials[id] = fade;
		}
		var mat = Material.Create( $"2009scape/surface_{id}.vmat", "shaders/2009scape/shade.shader" );
		mat.SetFeature( "F_RENDER_BACKFACES", 0 );
		mat.Attributes.Set( "NeedsLightProbe", true );
		mat.Attributes.Set( "UsesBakedLightingFromProbe", true );
		Texture color = Texture.White;
		if ( id >= 0 && floors.Sizes.TryGetValue( id, out int size ) )
		{
			try
			{
				if ( !prepared.TryGetValue(id,out var image) )
					image = (textures.Read(id),textures.Scroll[id]);
				mat.Set("g_vScroll",image.Scroll);
				color = Texture.Create( size, size ).WithData( image.Pixels ).WithMips().Finish();
				if ( floors.Effects[id] == 4 )
				{
					mat.SetFeature( "F_TRANSLUCENT", 1 );
					mat.Set("g_flWater",1f);
					water ??= Texture.Create(64,4096).WithData(HdTexture.Water()).Finish();
					mat.Set( "g_tRidged",water );
				}
				else if ( !floors.Opaque.Contains(id) ) mat.SetFeature( "F_ALPHA_TEST", 1 );
			}
			catch ( Exception error )
			{
				Log.Warning( $"HD texture {id}: {error.Message}. Using its cache average." );
				int hsl = floors.Average[id];
				color = Texture.Create( 1,1 ).WithData( new byte[] { CacheModel.Channel(hsl,1.0/3), CacheModel.Channel(hsl,0), CacheModel.Channel(hsl,-1.0/3), 255 } ).Finish();
			}
		}
		images[id] = color;
		mat.Set( "g_tColor",color );
		return materials[id] = mat;
	}
}

internal struct HdVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector3 Tangent;
	[VertexLayout.TexCoord(0)] public Vector2 UV;
	[VertexLayout.TexCoord(5)] public Vector4 Mix;
	[VertexLayout.TexCoord(4)] public Vector4 Surface;
	[VertexLayout.BlendIndices] public Color32 Bones;
	[VertexLayout.BlendWeight] public Color32 Weights;

	public HdVertex( Vector3 point, Vector3 normal, Vector2 uv, Vector4 color, byte bone = 0 )
	{
		Position = point;
		Normal = normal;
		Tangent = Vector3.Cross( normal,Math.Abs(normal.z) < 0.99f ? Vector3.Up : Vector3.Forward ).Normal;
		UV = uv;
		Surface = color;
		Bones = new Color32( bone,0,0,0 );
		Weights = new Color32( 255,0,0,0 );
	}
}

internal sealed class HdBatch
{
	readonly Dictionary<(int,int,int,int),int> ground = new();
	public IEnumerable<int> TextureIds()
	{
		foreach ( int id in buffers.Keys )
			if ( id >= 0 ) yield return id >= HdMaterial.BlendBase ? id-HdMaterial.BlendBase-1 : id;
		foreach ( var (a,b,c,d) in ground.Keys )
		{
			yield return (a>>16)-1;
			yield return (b>>16)-1;
			yield return (c>>16)-1;
			yield return (d>>16)-1;
		}
	}

	public List<HdVertex> Ground( int[] keys )
	{
		var key = (keys[0],keys[1],keys.Length > 2 ? keys[2] : keys[0],keys.Length > 3 ? keys[3] : keys[0]);
		if ( !ground.TryGetValue(key,out int id) ) ground[key] = id = -2-ground.Count;
		return Buffer(id);
	}

	readonly Dictionary<int,List<HdVertex>> buffers = new();
	public readonly List<Vector3> Points = new();
	public readonly List<int> Indices = new();
	public List<HdVertex> Buffer( int id )
	{
		if ( !buffers.TryGetValue(id,out var list) ) buffers[id] = list = new();
		return list;
	}

	readonly Dictionary<(int Material,int Start),byte> faceSurfaces = new();
	readonly Dictionary<int,float> widths = new();

	public void Mark( int material,int start,int model )
	{
		byte surface = SurfaceRules.Model(model);
		if ( surface != 0 ) faceSurfaces[(material,start)] = surface;
		float width = SurfaceRules.Seam(model);
		if ( width > 0 ) widths[material] = width*WorldTerrain.Unit;
	}

	// Pair opposed open edges on selected modular models. The extra strips
	// are visual only and never close gaps in the player's collision mesh.
	public void Stitch()
	{
		foreach ( var (material,width) in widths )
		{
			var list = buffers[material];
			var edges = new Dictionary<(Vector3,Vector3),(HdVertex A,HdVertex B)>();
			for ( int i = 0; i < list.Count; i++ )
			{
				var a = list[i];
				var b = list[i%3 == 2 ? i-2 : i+1];
				if ( !edges.Remove((b.Position,a.Position)) ) edges[(a.Position,b.Position)] = (a,b);
			}
			var open = edges.Values.ToArray();
			var used = new HashSet<int>();
			for ( int i = 0; i < open.Length; i++ )
			{
				if ( used.Contains(i) ) continue;
				var (a,b) = open[i];
				var side = b.Position-a.Position;
				if ( side.Length < width ) continue;
				for ( int j = i+1; j < open.Length; j++ )
				{
					if ( used.Contains(j) ) continue;
					var (c,d) = open[j];
					if ( a.Position.Distance(d.Position) > width || b.Position.Distance(c.Position) > width ) continue;
					if ( Vector3.Dot(side.Normal,(d.Position-c.Position).Normal) > -0.99f ) continue;
					var normal = Vector3.Cross(-side,c.Position-b.Position).Normal;
					if ( normal.IsNearlyZero() ) continue;
					a.Normal = b.Normal = c.Normal = d.Normal = normal;
					faceSurfaces[(material,list.Count)] = byte.MaxValue;
					faceSurfaces[(material,list.Count+3)] = byte.MaxValue;
					list.AddRange([b,a,c,a,d,c]);
					used.Add(j);
					break;
				}
			}
		}
	}

	public void Place( HdBatch part, Vector3 origin, Rotation rotation, bool solid, bool mirror, Func<Vector3,float> contour, byte surface = 0 )
	{
		foreach ( var (texture,triangles) in part.buffers )
		{
			var list = Buffer(texture);
			int start = list.Count;
			for ( int i = 0; i < triangles.Count; i++ )
			{
				var v = triangles[mirror ? i/3*3+2-i%3 : i];
				if ( mirror ) { v.Position.x *= -1; v.Normal.x *= -1; v.Tangent.x *= -1; }
				v.Position = origin + rotation*v.Position;
				if ( contour != null ) v.Position.z += contour(v.Position);
				v.Normal = rotation*v.Normal;
				v.Tangent = rotation*v.Tangent;
				list.Add(v);
				if ( solid && i%3 == 2 )
				{
					byte slot = part.faceSurfaces.GetValueOrDefault((texture,i-2),surface);
					if ( slot != byte.MaxValue ) Collision(list[start+i-2].Position,list[start+i-1].Position,list[start+i].Position,slot);
				}
			}
		}
	}

	readonly List<byte> surfaces = new();
	public void AddCollision( ModelBuilder model )
	{
		foreach ( var name in new[] { "default","wood","metal","grass","dirt","glass","fabric","ceramic" } )
			model.AddSurface(GameResource.Load<Surface>($"surfaces/{name}.surface"));
		model.AddCollisionMesh(Points,Indices,surfaces);
	}

	public void Collision( Vector3 a, Vector3 b, Vector3 c, byte surface = 0 )
	{
		surfaces.Add(surface);
		int i = Points.Count;
		Points.Add(a); Points.Add(b); Points.Add(c);
		Indices.Add(i); Indices.Add(i+1); Indices.Add(i+2);
	}

	public bool Build( ModelBuilder model, HdMaterial materials, BBox? bounds = null )
	{
		foreach ( var (id,list) in buffers )
		{
			if ( list.Count == 0 ) continue;
			var mesh = new Mesh( id < -1 ? materials.Ground(ground.First(pair => pair.Value == id).Key) : materials.Get(id) ) { Bounds = bounds ?? BBox.FromPoints( list.Select( v => v.Position ).ToArray() ) };
			mesh.CreateVertexBuffer( list.Count,list.ToArray() );
			mesh.CreateIndexBuffer( list.Count,Enumerable.Range(0,list.Count).ToArray() );
			model.AddMesh( mesh );
		}
		if ( Points.Count != 0 ) AddCollision(model);
		return buffers.Count > 0;
	}
}
