namespace RuneScape;

internal sealed class HdMaterial( Cache530 cache, Floors floors )
{
	public const int BlendBase = 65536;
	Texture water;
	readonly HdTexture textures = new( cache,floors );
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
				var rgba = textures.Read( id );
				color = Texture.Create( size, size ).WithData( rgba ).WithMips().Finish();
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
	readonly Dictionary<int,List<HdVertex>> buffers = new();
	public readonly List<Vector3> Points = new();
	public readonly List<int> Indices = new();
	public List<HdVertex> Buffer( int id )
	{
		if ( !buffers.TryGetValue(id,out var list) ) buffers[id] = list = new();
		return list;
	}

	public void Place( HdBatch part, Vector3 origin, Rotation rotation, bool solid, bool mirror, Func<Vector3,float> contour )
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
				if ( solid && i%3 == 2 ) Collision(list[start+i-2].Position,list[start+i-1].Position,list[start+i].Position);
			}
		}
	}

	public void Collision( Vector3 a, Vector3 b, Vector3 c )
	{
		int i = Points.Count;
		Points.Add(a); Points.Add(b); Points.Add(c);
		Indices.Add(i); Indices.Add(i+1); Indices.Add(i+2);
	}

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
		if ( Points.Count != 0 ) model.AddCollisionMesh( Points,Indices );
		return buffers.Count > 0;
	}
}
