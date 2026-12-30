namespace RuneScape;

internal sealed class HdMaterial( Cache530 cache, Floors floors )
{
	public const int BlendBase = 65536, OverlayBase = 131072, GroundBase = 196608, CeilingBase = 262144, AnimatedBase = 327680, FadeBase = 393216;
	Texture water, waterfall;
	readonly System.Collections.Concurrent.ConcurrentDictionary<int,byte> resident = new();
	readonly System.Collections.Concurrent.ConcurrentDictionary<int,byte> decoding = new();
	readonly HdTexture textures = new( cache,floors );
	readonly System.Collections.Concurrent.ConcurrentDictionary<int,(byte[] Pixels,Vector2 Scroll)> prepared = new();

	internal void Prepare( Cache530 reader,IEnumerable<int> ids )
	{
		// Dependency graphs have mutable scratch buffers. Only share finished images.
		var decoder = new HdTexture(reader,floors);
		foreach ( int id in ids.Distinct() )
		{
			if ( !floors.Sizes.ContainsKey(id) || resident.ContainsKey(id) || prepared.ContainsKey(id) || !decoding.TryAdd(id,0) ) continue;
			try
			{
				var pixels = decoder.Read(id);
				if ( !resident.ContainsKey(id) ) prepared.TryAdd(id,(pixels,decoder.Scroll[id]));
			}
			catch ( Exception e ) { Log.Warning($"Texture {id} prefetch: {e.Message}"); }
			finally { decoding.TryRemove(id,out _); }
		}
	}
	readonly Dictionary<int,(Texture Color,Vector2 Scroll)> images = new();
	readonly Dictionary<int,Material> materials = new();
	public enum Mode { Solid, Cutout, Blend, Overlay, Water, Ceiling, Animated, Terrain, Waterfall }
	public static int TextureId(int key) => key<BlendBase ? key : key%BlendBase-1;
	public Mode RenderMode(int key)
	{
		int id = TextureId(key);
		if ( floors.Effects.GetValueOrDefault(id)==4 ) return Mode.Water;
		if ( key>=FadeBase ) return Mode.Overlay;
		if ( floors.Effects.GetValueOrDefault(id)==5 ) return Mode.Waterfall;
		if ( key>=AnimatedBase ) return Mode.Animated;
		if ( key>=CeilingBase ) return Mode.Ceiling;
		if ( key>=GroundBase ) return Mode.Terrain;
		if ( key>=OverlayBase ) return Mode.Overlay;
		if ( key>=BlendBase ) return Mode.Blend;
		return id>=0 && !floors.Opaque.Contains(id) ? Mode.Cutout : Mode.Solid;
	}

	public Material Get(Mode mode)
	{
		int key = (int)mode;
		if ( materials.TryGetValue(key,out var cached) ) return cached;
		var mat = Material.Create($"2009scape/{mode}.vmat","shaders/2009scape/shade.shader");
		mat.Attributes.Set("NeedsLightProbe",true);
		mat.Attributes.Set("UsesBakedLightingFromProbe",true);
		// Keep the terrain passes behind coplanar scenery even when pitched vertically.
		if ( mode == Mode.Ceiling ) mat.Set("g_flLayer",-5f);
		if ( mode == Mode.Terrain ) mat.Set("g_flLayer",-4f);
		if ( mode == Mode.Overlay )
		{
			mat.Set("g_flLayer",-2f);
			mat.SetFeature("F_GROUND_BLEND",1);
		}
		if ( mode == Mode.Cutout ) mat.SetFeature("F_ALPHA_TEST",1);
		if ( mode is Mode.Blend or Mode.Overlay or Mode.Water or Mode.Waterfall ) mat.SetFeature("F_TRANSLUCENT",1);
		if ( mode == Mode.Blend ) mat.Set("g_flLayer",1f);
		if ( mode==Mode.Waterfall )
		{
			mat.SetFeature("F_WATERFALL",1);
			waterfall ??= Texture.Create(64,4224).WithData(HdTexture.Water(true)).Finish();
			mat.Set("g_tRidged",waterfall);
			mat.Set("g_flRSUnit",WorldTerrain.Unit);
		}
		if ( mode==Mode.Water )
		{
			mat.SetFeature("F_WATER_SURFACE",1);
			water ??= Texture.Create(64,4224).WithData(HdTexture.Water()).Finish();
			mat.Set("g_tRidged",water);
		}
		return materials[key] = mat;
	}

	public Vector3 Image(int id)
	{
		if ( id<0 || !floors.Sizes.TryGetValue(id,out int size) ) return new Vector3(-1,0,0);
		if ( !images.TryGetValue(id,out var resource) )
		{
			try
			{
				if ( !prepared.TryRemove(id,out var image) )
					image = (textures.Read(id),textures.Scroll[id]);
				resource = (Texture.Create(size,size).WithData(image.Pixels).WithMips().Finish(),image.Scroll);
			}
			catch ( Exception error )
			{
				Log.Warning($"HD texture {id}: {error.Message}. Using its cache average.");
				int hsl = floors.Average[id];
				resource = (Texture.Create(1,1).WithData(new byte[] { CacheModel.Channel(hsl,1.0/3), CacheModel.Channel(hsl,0), CacheModel.Channel(hsl,-1.0/3), 255 }).Finish(),Vector2.Zero);
			}
			images[id] = resource;
			resident.TryAdd(id,0);
			prepared.TryRemove(id,out _);
		}
		if ( floors.Effects.GetValueOrDefault(id)==5 )
			return new Vector3(resource.Color.Index,floors.EffectArgs.GetValueOrDefault(id),0);
		return new Vector3(resource.Color.Index,resource.Scroll.x,resource.Scroll.y);
	}
}

internal struct HdVertex
{
	public byte DepthOrder;
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.TexCoord(0)] public Vector2 UV;
	[VertexLayout.TexCoord(4)] public Color32 Packed;
	// Store gamma-encoded colour so dark palette entries survive UNORM8 quantization.
	static readonly byte[] Gamma = Enumerable.Range(0,4097).Select(i=>(byte)Math.Round(255*Math.Pow(i/4096.0,1/2.2))).ToArray();
	static byte Pack(float c) => Gamma[Math.Clamp((int)(c*4096+0.5f),0,4096)];
	public readonly Vector4 Surface => new(MathF.Pow(Packed.r/255f,2.2f),MathF.Pow(Packed.g/255f,2.2f),MathF.Pow(Packed.b/255f,2.2f),Packed.a/255f);
	[VertexLayout.BlendIndices] public Color32 Bones;
	[VertexLayout.BlendWeight] public Color32 Weights;

	public HdVertex( Vector3 point, Vector3 normal, Vector2 uv, Vector4 color, byte bone = 0 )
	{
		Position = point;
		Normal = normal;
		UV = uv;
		Packed = new Color32(Pack(color.x),Pack(color.y),Pack(color.z),(byte)Math.Clamp((int)(color.w*255+0.5f),0,255));
		Bones = new Color32( bone,0,0,0 );
		Weights = new Color32( 255,0,0,0 );
	}
}

// Static meshes never need blend indices or weights. Keep the bindless
// descriptor out of CPU placement/collision data until upload.
internal struct WorldVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.TexCoord(0)] public Vector2 UV;
	[VertexLayout.TexCoord(4)] public Color32 Packed;
	[VertexLayout.TexCoord(5)] public Vector4 Image;
}

internal struct RigVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.TexCoord(0)] public Vector2 UV;
	[VertexLayout.TexCoord(4)] public Color32 Packed;
	[VertexLayout.TexCoord(5)] public Vector4 Image;
	[VertexLayout.BlendIndices] public Color32 Bones;
	[VertexLayout.BlendWeight] public Color32 Weights;
}

internal sealed partial class HdBatch
{
	public IEnumerable<int> TextureIds()
	{
		foreach ( int id in buffers.Keys )
			if ( id >= 0 ) yield return HdMaterial.TextureId(id);
	}

	readonly Dictionary<int,List<HdVertex>> buffers = new();
	public int VertexCount => buffers.Values.Sum(list=>list.Count);
	public readonly List<Vector3> Points = new();
	public readonly List<int> Indices = new();
	public List<HdVertex> Buffer( int id )
	{
		if ( !buffers.TryGetValue(id,out var list) ) buffers[id] = list = new();
		return list;
	}

	readonly Dictionary<(int Material,int Start),SurfaceRules.Rule> faceSurfaces = new();
	readonly Dictionary<int,float> widths = new();

	public void ReverseFace(int material)
	{
		var list = buffers[material];
		int first = list.Count;
		// Hazard triggers already emit both windings in Contact.
		if ( faceSurfaces.TryGetValue((material,first-3),out var rule) )
			faceSurfaces[(material,first)] = rule with { Damage = null };
		for ( int i=1; i<=3; i++ )
		{
			var vertex = list[first-i];
			vertex.Normal = -vertex.Normal;
			list.Add(vertex);
		}
	}

	public void Mark( int material,int start,int model,SurfaceRules.Rule rule )
	{
		if ( rule != default ) faceSurfaces[(material,start)] = rule;
		var patch = SurfaceRules.PatchFor(model);
		if ( patch == null ) return;
		if ( patch.Boundaries || patch.BaseHeight > 0 || patch.UndersideWidth > 0 )
		{
			if ( !repair.TryGetValue(model,out var faces) ) repair[model] = faces = new();
			faces.Add((material,start));
		}
		float width = patch.Width;
		if ( width > 0 ) widths[material] = width*WorldTerrain.Unit;
	}

	// Stitch matching boundaries with the surface of the originating face.
	public void Stitch()
	{
		if ( repair.Count==0 && widths.Count==0 ) return;
		var starts=buffers.ToDictionary(pair=>pair.Key,pair=>pair.Value.Count);
		foreach ( var (id,faces) in repair ) CloseEdges(id,faces);
		foreach ( var (material,width) in widths )
		{
			var list = buffers[material];
			var edges = new Dictionary<(Vector3,Vector3),(HdVertex A,HdVertex B,SurfaceRules.Rule Slot)>();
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
		CullHiddenPatches(starts);
	}

	// Some cave ceilings are tessellated panels exactly on the floor
	// above. That floor already draws both sides. Keep the physical triangles.
	public bool CeilingPanel(out float height)
	{
		height = 0;
		if ( buffers.Count!=1 ) return false;
		var list = buffers.Values.First();
		if ( list.Count==0 ) return false;
		height = list[0].Position.z;
		if ( height<=0 ) return false;
		foreach ( var v in list )
			if ( v.Position.z!=height || Math.Abs(v.Position.x)>WorldTerrain.TileSize/2 ||
				Math.Abs(v.Position.y)>WorldTerrain.TileSize/2 || v.Normal.z<=0 ) return false;
		return true;
	}

	public void Place( HdBatch part, Vector3 origin, Rotation rotation, bool solid, bool mirror, Func<Vector3,float> contour, byte surface = 0, bool covered = false,bool ceiling = false,int plane = -1 )
	{
		foreach ( var (texture,triangles) in part.buffers )
		{
			// A sloped or cut-away upper floor may only cover part of a ceiling.
			// Give that floor depth priority without moving either collision mesh.
			var list = Buffer(ceiling && texture<HdMaterial.BlendBase ? HdMaterial.CeilingBase+texture+1 : texture);
			int start = list.Count;
			for ( int i = 0; i < triangles.Count; i++ )
			{
				var v = triangles[mirror ? i/3*3+2-i%3 : i];
				if ( mirror ) { v.Position.x *= -1; v.Normal.x *= -1; }
				v.Position = origin + rotation*v.Position;
				if ( contour != null ) v.Position.z += contour(v.Position);
				// Stacked walls overlap at story boundaries. Within a story,
				// painted trim and textures take precedence over black backing.
				if ( plane>=0 && !ceiling && texture<HdMaterial.BlendBase )
				{
					var color = v.Packed;
					int detail = texture>=0 ? 2 : (color.r|color.g|color.b)==0 ? 0 : 1;
					v.DepthOrder = (byte)(plane*3+detail);
				}
				v.Normal = rotation*v.Normal;
				list.Add(v);
				if ( i%3 == 2 )
				{
					var rule = part.faceSurfaces.GetValueOrDefault((texture,i-2));
					Contact(list[start+i-2].Position,list[start+i-1].Position,list[start+i].Position,rule,solid,surface);
				}
			}
			if ( covered ) list.RemoveRange(start,list.Count-start);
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
		passable?.Cook();
		if ( hazards != null ) foreach ( var group in hazards.Values ) group.Cook();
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
		foreach ( var name in SurfaceRules.Names )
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

	sealed class Draw
	{
		public HdMaterial.Mode Mode;
		public BBox Bounds;
		public int[] Indices;
		public WorldVertex[] World;
		public RigVertex[] Rig;
		public readonly List<(int Id,int Start,int End)> Images = new();
	}
	public Material OpacityMaterial;
	readonly List<Draw> uploads = new();

	// Only called on completed static batches, before publishing to the scene.
	public void PrepareBuffers(HdMaterial materials,bool skinned=false)
	{
		foreach ( var group in buffers.Where(pair=>pair.Value.Count>0)
			// Composite underlays before edge fans in the same transparent draw.
			.OrderBy(pair=>pair.Key>=HdMaterial.FadeBase ? pair.Key-HdMaterial.FadeBase : pair.Key)
			.GroupBy(pair=>materials.RenderMode(pair.Key)) )
		{
			var point = group.First().Value[0].Position;
			var draw = new Draw { Mode = group.Key, Bounds = new BBox(point,point),
				Indices = new int[group.Sum(pair=>pair.Value.Count)] };
			int index=0,total=0;
			foreach ( var (id,list) in group )
			{
				// Consecutive triangle fans reuse most vertices. Compact in place
				// without merging UV, colour, normal or skin seams.
				int count = 0;
				for ( int i=0; i<list.Count; i++ )
				{
					var v = list[i];
					int match = -1;
					for ( int j=count-1; j>=0 && j>=count-4; j-- )
					{
						var other = list[j];
						if ( other.Position.Equals(v.Position) && other.Normal.Equals(v.Normal) &&
							other.DepthOrder==v.DepthOrder && other.UV.Equals(v.UV) && other.Packed.Equals(v.Packed) &&
							other.Bones.Equals(v.Bones) && other.Weights.Equals(v.Weights) )
						{ match = j; break; }
					}
					if ( match<0 )
					{
						list[match=count++] = v;
						draw.Bounds = draw.Bounds.AddPoint(v.Position);
					}
					draw.Indices[index++] = match+total;
				}
				draw.Images.Add((HdMaterial.TextureId(id),total,total+count));
				total += count;
			}
			if ( skinned ) draw.Rig = new RigVertex[total];
			else draw.World = new WorldVertex[total];
			int slot = 0;
			foreach ( var (_,list) in group )
			{
				var (_,start,end) = draw.Images[slot++];
				for ( int i=start; i<end; i++ )
				{
					var v = list[i-start];
					if ( skinned ) draw.Rig[i] = new RigVertex { Position=v.Position,Normal=v.Normal,
						UV=v.UV,Packed=v.Packed,Bones=v.Bones,Weights=v.Weights };
					else draw.World[i] = new WorldVertex { Position=v.Position,Normal=v.Normal,UV=v.UV,Packed=v.Packed,Image=new Vector4(0,0,0,v.DepthOrder) };
				}
				list.Clear();
				list.TrimExcess();
			}
			uploads.Add(draw);
		}
		buffers.Clear();
	}

	public IEnumerable<int> Upload(ModelBuilder model,HdMaterial materials,BBox? bounds=null)
	{
		foreach ( var draw in uploads )
		{
			foreach ( var (id,start,end) in draw.Images )
			{
				var image = materials.Image(id);
				if ( draw.World != null )
					for ( int i=start; i<end; i++ ) draw.World[i].Image = new Vector4(image,draw.World[i].Image.w);
				else
					for ( int i=start; i<end; i++ ) draw.Rig[i].Image = new Vector4(image,0);
			}
			var mesh = new Mesh(draw.Mode == HdMaterial.Mode.Animated ? OpacityMaterial : materials.Get(draw.Mode)) { Bounds = bounds ?? draw.Bounds };
			if ( draw.World != null ) mesh.CreateVertexBuffer(draw.World.Length,draw.World);
			else mesh.CreateVertexBuffer(draw.Rig.Length,draw.Rig);
			mesh.CreateIndexBuffer(draw.Indices.Length,draw.Indices);
			model.AddMesh(mesh);
			draw.World=null;
			draw.Rig=null;
			draw.Indices=null;
			yield return 0;
		}
		uploads.Clear();
	}
	public bool HasBuffers => uploads.Count > 0;

	public bool Build( ModelBuilder model, HdMaterial materials, BBox? bounds = null,bool skinned=false )
	{
		PrepareBuffers(materials,skinned);
		if ( !HasBuffers ) return false;
		foreach ( var _ in Upload(model,materials,bounds) ) {}
		if ( Points.Count != 0 ) AddCollision(model);
		return true;
	}
}
