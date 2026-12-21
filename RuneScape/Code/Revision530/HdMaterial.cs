namespace RuneScape;

internal sealed class HdMaterial( Cache530 cache, Floors floors )
{
	public const int BlendBase = 65536, OverlayBase = 131072, GroundBase = 196608;
	Texture water;
	readonly System.Collections.Concurrent.ConcurrentDictionary<int,byte> resident = new();
	readonly HdTexture textures = new( cache,floors );
	readonly System.Collections.Concurrent.ConcurrentDictionary<int,(byte[] Pixels,Vector2 Scroll)> prepared = new();

	internal void Prepare( Cache530 reader,IEnumerable<int> ids )
	{
		// Dependency graphs have mutable scratch buffers. Only share finished images.
		var decoder = new HdTexture(reader,floors);
		foreach ( int id in ids.Distinct() )
		{
			if ( !floors.Sizes.ContainsKey(id) || resident.ContainsKey(id) || prepared.ContainsKey(id) ) continue;
			try { prepared.TryAdd(id,(decoder.Read(id),decoder.Scroll[id])); }
			catch ( Exception e ) { Log.Warning($"Texture {id} prefetch: {e.Message}"); }
		}
	}
	readonly Dictionary<int,(Texture Color,Vector2 Scroll)> images = new();
	readonly Dictionary<int,Material> materials = new();
	public Material Get( int id )
	{
		if ( materials.TryGetValue( id, out var result ) ) return result;
		int key = id;
		bool ground = id>=GroundBase, fade = !ground && id>=BlendBase;
		if ( ground || fade ) id -= (ground ? GroundBase : id>=OverlayBase ? OverlayBase : BlendBase)+1;
		var mat = Material.Create( $"2009scape/surface_{key}.vmat", "shaders/2009scape/shade.shader" );
		mat.SetFeature( "F_RENDER_BACKFACES", 0 );
		mat.Attributes.Set( "NeedsLightProbe", true );
		mat.Attributes.Set( "UsesBakedLightingFromProbe", true );
		if ( fade )
		{
			mat.SetFeature("F_TRANSLUCENT",1);
			mat.Set("g_flLayer",key>=OverlayBase ? 2f : 1f);
		}
		Texture color = Texture.White;
		if ( id >= 0 && floors.Sizes.TryGetValue( id, out int size ) )
		{
			try
			{
				if ( !images.TryGetValue(id,out var resource) )
				{
					if ( !prepared.TryRemove(id,out var image) )
						image = (textures.Read(id),textures.Scroll[id]);
					resource = (Texture.Create(size,size).WithData(image.Pixels).WithMips().Finish(),image.Scroll);
					images[id] = resource;
					resident.TryAdd(id,0);
				}
				mat.Set("g_vScroll",resource.Scroll);
				color = resource.Color;
				if ( floors.Effects[id] == 4 )
				{
					mat.SetFeature( "F_TRANSLUCENT", 1 );
					mat.SetFeature("F_WATER_SURFACE",1);
					water ??= Texture.Create(64,4224).WithData(HdTexture.Water()).Finish();
					mat.Set( "g_tRidged",water );
				}
				else if ( !fade && !ground && !floors.Opaque.Contains(id) ) mat.SetFeature( "F_ALPHA_TEST", 1 );
			}
			catch ( Exception error )
			{
				Log.Warning( $"HD texture {id}: {error.Message}. Using its cache average." );
				int hsl = floors.Average[id];
				color = Texture.Create( 1,1 ).WithData( new byte[] { CacheModel.Channel(hsl,1.0/3), CacheModel.Channel(hsl,0), CacheModel.Channel(hsl,-1.0/3), 255 } ).Finish();
			}
		}
		mat.Set( "g_tColor",color );
		return materials[key] = mat;
	}
}

internal struct HdVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector3 Tangent;
	[VertexLayout.TexCoord(0)] public Vector2 UV;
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

internal sealed partial class HdBatch
{
	public IEnumerable<int> TextureIds()
	{
		foreach ( int id in buffers.Keys )
			if ( id >= 0 ) yield return id >= HdMaterial.GroundBase ? id-HdMaterial.GroundBase-1 : id >= HdMaterial.OverlayBase ? id-HdMaterial.OverlayBase-1 : id >= HdMaterial.BlendBase ? id-HdMaterial.BlendBase-1 : id;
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

	public void ReverseFace(int material)
	{
		var list = buffers[material];
		int first = list.Count;
		faceSurfaces[(material,first)] = byte.MaxValue;
		for ( int i=1; i<=3; i++ )
		{
			var vertex = list[first-i];
			vertex.Normal = -vertex.Normal;
			list.Add(vertex);
		}
	}

	public void Mark( int material,int start,int model )
	{
		int texture = material >= HdMaterial.BlendBase ? material-HdMaterial.BlendBase-1 : material;
		byte surface = !SurfaceRules.Solid(model) ? byte.MaxValue :
			SurfaceRules.Separate(model,texture) ? SurfaceRules.Secondary(model) : SurfaceRules.Model(model);
		if ( SurfaceRules.Caps(model) != null || SurfaceRules.BaseHeight(model) > 0 || SurfaceRules.Underside(model) > 0 )
		{
			if ( !repair.TryGetValue(model,out var faces) ) repair[model] = faces = new();
			faces.Add((material,start));
		}
		if ( surface == 0 ) surface = SurfaceRules.Floor(texture);
		if ( surface != 0 ) faceSurfaces[(material,start)] = surface;
		float width = SurfaceRules.Seam(model);
		if ( width > 0 ) widths[material] = width*WorldTerrain.Unit;
	}

	// Stitch matching boundaries with the surface of the originating face.
	public void Stitch()
	{
		foreach ( var (id,faces) in repair ) CloseEdges(id,faces);
		foreach ( var (material,width) in widths )
		{
			var list = buffers[material];
			var edges = new Dictionary<(Vector3,Vector3),(HdVertex A,HdVertex B,byte Slot)>();
			for ( int i = 0; i < list.Count; i++ )
			{
				var a = list[i];
				var b = list[i%3 == 2 ? i-2 : i+1];
				if ( !edges.Remove((b.Position,a.Position)) ) edges[(a.Position,b.Position)] = (a,b,faceSurfaces.GetValueOrDefault((material,i-i%3)));
			}
			var open = edges.Values.ToArray();
			var used = new HashSet<int>();
			for ( int i = 0; i < open.Length; i++ )
			{
				if ( used.Contains(i) ) continue;
				var (a,b,slot) = open[i];
				var side = b.Position-a.Position;
				if ( side.Length < width ) continue;
				for ( int j = i+1; j < open.Length; j++ )
				{
					if ( used.Contains(j) ) continue;
					var (c,d,other) = open[j];
					if ( slot != other ) continue;
					if ( a.Position.Distance(d.Position) > width || b.Position.Distance(c.Position) > width ) continue;
					if ( Vector3.Dot(side.Normal,(d.Position-c.Position).Normal) > -0.99f ) continue;
					var normal = Vector3.Cross(-side,c.Position-b.Position).Normal;
					if ( normal.IsNearlyZero() ) continue;
					a.Normal = b.Normal = c.Normal = d.Normal = normal;
					faceSurfaces[(material,list.Count)] = slot;
					faceSurfaces[(material,list.Count+3)] = slot;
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

	// One range per collidable placement, in the triangle order supplied to AddCollisionMesh.
	public readonly List<(int End,int Label)> Placements = new();
	public void RecordPlacement(int label)
	{
		if ( surfaces.Count > (Placements.Count==0 ? 0 : Placements[^1].End) )
			Placements.Add((surfaces.Count,label));
	}

	readonly List<byte> surfaces = new();
	static readonly Sandbox.Diagnostics.ProfileScope cook = new("RS collision");
	public Model CollisionModel { get; private set; }
	public void Cook()
	{
		if ( Points.Count == 0 ) return;
		using var scope = cook.Start();
		var model = Model.Builder;
		AddCollision(model);
		CollisionModel = model.Create();
		Points.Clear();
		Points.TrimExcess();
		Indices.Clear();
		Indices.TrimExcess();
		surfaces.Clear();
		surfaces.TrimExcess();
	}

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

	readonly List<(int Material,HdVertex[] Vertices,int[] Indices,BBox Bounds)> uploads = new();

	// Only called on completed static batches, before publishing to the scene.
	public void PrepareBuffers()
	{
		foreach ( var (id,list) in buffers.OrderBy(pair=>pair.Key) )
		{
			if ( list.Count == 0 ) continue;
			// Consecutive triangle fans reuse most vertices. Compact in place
			// without merging UV, colour, normal or skin seams.
			var indices = new int[list.Count];
			var box = new BBox(list[0].Position,list[0].Position);
			int count = 0;
			for ( int i=0; i<list.Count; i++ )
			{
				var v = list[i];
				int match = -1;
				for ( int j=count-1; j>=0 && j>=count-4; j-- )
				{
					var other = list[j];
					if ( other.Position.Equals(v.Position) && other.Normal.Equals(v.Normal) &&
						other.UV.Equals(v.UV) && other.Surface.Equals(v.Surface) &&
						other.Tangent.Equals(v.Tangent) && other.Bones.Equals(v.Bones) && other.Weights.Equals(v.Weights) )
					{ match = j; break; }
				}
				if ( match<0 )
				{
					list[match=count++] = v;
					box = box.AddPoint(v.Position);
				}
				indices[i] = match;
			}
			list.RemoveRange(count,list.Count-count);
			uploads.Add((id,list.ToArray(),indices,box));
			list.Clear();
			list.TrimExcess();
		}
		buffers.Clear();
	}

	public IEnumerable<int> Upload(ModelBuilder model,HdMaterial materials)
	{
		int size = 0;
		foreach ( var (id,vertices,indices,bounds) in uploads )
		{
			var mesh = new Mesh(materials.Get(id)) { Bounds = bounds };
			mesh.CreateVertexBuffer(vertices.Length,vertices);
			mesh.CreateIndexBuffer(indices.Length,indices);
			model.AddMesh(mesh);
			size += vertices.Length+1024;
			if ( size >= 60000 ) { size = 0; yield return 0; }
		}
		uploads.Clear();
	}
	public bool HasBuffers => uploads.Count > 0;

	public bool Build( ModelBuilder model, HdMaterial materials, BBox? bounds = null )
	{
		foreach ( var (id,list) in buffers )
		{
			if ( list.Count == 0 ) continue;
			var mesh = new Mesh( materials.Get(id) ) { Bounds = bounds ?? BBox.FromPoints( list.Select( v => v.Position ).ToArray() ) };
			mesh.CreateVertexBuffer( list.Count,list.ToArray() );
			mesh.CreateIndexBuffer( list.Count,Enumerable.Range(0,list.Count).ToArray() );
			model.AddMesh( mesh );
		}
		if ( Points.Count != 0 ) AddCollision(model);
		return buffers.Count > 0;
	}
}
