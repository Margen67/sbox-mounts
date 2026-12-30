namespace RuneScape;

internal sealed class WorldTerrain( RuneScapeMount mount, Dictionary<(int,int),RegionData> regions, int rx, int ry )
{
	// SceneGraph's HD overlay and underlay outlines. Rotation applies to
	// coordinates in the square rather than to the complete world tile.
	// The client uses OVERLAY_SHAPE_VERTICES for the uncovered ground
	// and UNDERLAY_SHAPE_VERTICES for the painted floor in buildGlShapedTiles.
	static readonly int[][] Overlay =
	[
		[0,128,0,0,128,0,128,128], [128,0,128,128,0,128], [0,0,128,0,128,128,64,128],
		[0,128,0,0,128,0,64,128], [0,0,64,128,0,128], [128,128,64,128,128,0],
		[64,0,128,0,128,128,64,128], [128,0,128,128,0,128,0,64,64,0], [0,0,64,0,0,64],
		[0,0,128,0,128,128,64,96,32,64], [0,128,0,0,32,64,64,96,128,128],
		[0,128,0,0,32,32,96,32,128,0,128,128]
	];
	internal static readonly int[][] Underlay =
	[
		Overlay[0], [0,128,0,0,128,0], Overlay[4],Overlay[5],Overlay[2],Overlay[3],
		[64,128,0,128,0,0,64,0],Overlay[8],Overlay[7],Overlay[10],Overlay[9],[0,0,128,0,96,32,32,32]
	];

	public const float Unit = TileSize / 128;
	public const float TileSize = RuneNpc.Size * 42.5f;
	public static Vector3 Origin( int x,int y ) => new Vector3( 3232-y*64,x*64-3232,0 )*TileSize;
	public static Vector3 Local( float x,float y,float height ) => new Vector3( -y*128,x*128,height )*Unit;

	RegionData.Tile Tile( int x,int y,int p )
	{
		if ( !regions.TryGetValue((rx+(x>>6),ry+(y>>6)),out var region) || region == null )
		{
			region = regions[(rx,ry)];
			x = Math.Clamp(x,0,63);
			y = Math.Clamp(y,0,63);
		}
		int a = x&63, b = y&63;
		return p < 0 ? region.Bed?[a,b] ?? region.Tiles[0,a,b] : region.Tiles[p,a,b];
	}

	public float Height( float x,float y,int p )
	{
		int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y);
		float u = x-i, v = y-j;
		return (Tile(i,j,p).Height*(1-u)+Tile(i+1,j,p).Height*u)*(1-v) +
			(Tile(i,j+1,p).Height*(1-u)+Tile(i+1,j+1,p).Height*u)*v;
	}

	// Partial shoreline tiles also contain high dry corners. Only corners
	// with positive water depth describe the height of the liquid.
	public float WaterLevel(int x,int y)
	{
		float level = float.PositiveInfinity;
		for ( int i=x; i<=x+1; i++ )
		for ( int j=y; j<=y+1; j++ )
		{
			float h = Tile(i,j,0).Height;
			if ( h>Tile(i,j,-1).Height ) level = Math.Min(level,h);
		}
		return float.IsPositiveInfinity(level) ? Math.Min(Math.Min(Tile(x,y,0).Height,Tile(x+1,y,0).Height),
			Math.Min(Tile(x,y+1,0).Height,Tile(x+1,y+1,0).Height)) : level;
	}

	internal static Vector3 Linear( int rgb ) => new( MathF.Pow((rgb>>16&255)/255f,2.2f),
		MathF.Pow((rgb>>8&255)/255f,2.2f),MathF.Pow((rgb&255)/255f,2.2f) );

	Dictionary<(int,int,int),Vector3> colors;
	Vector3 Blend( int x,int y,int p )
	{
		colors ??= new();
		if ( colors.TryGetValue((x,y,p),out var color) ) return color;
		// FluType's weighted hue and the SceneGraph sliding floor window.
		float hue = 0, sat = 0, light = 0, weight = 0;
		int count = 0;
		for ( int i = x-4; i <= x+5; i++ )
		for ( int j = y-4; j <= y+5; j++ )
		{
			if ( !mount.Floors.Under.TryGetValue(Tile(i,j,p).Underlay,out var floor) ) continue;
			int rgb = floor.Rgb;
			float r = (rgb>>16&255)/256f, g = (rgb>>8&255)/256f, b = (rgb&255)/256f;
			float hi = Math.Max(r,Math.Max(g,b)), lo = Math.Min(r,Math.Min(g,b)), d = hi-lo, l = (hi+lo)/2;
			float s = d == 0 ? 0 : d/(1-Math.Abs(2*l-1));
			float h = d == 0 ? 0 : (hi == r ? (g-b)/d : hi == g ? 2+(b-r)/d : 4+(r-g)/d)/6;
			float w = Math.Max(1,(int)(Math.Min(l,1-l)*s*512));
			hue += (int)(h*w);
			sat += s;
			light += l;
			weight += w;
			count++;
		}
		if ( count == 0 ) return Vector3.One;
		int hsl = (((int)(hue/weight*64)&63)<<10) | (Math.Min(7,(int)(sat/count*8))<<7) | (int)(light/count*128);
		var value = CacheModel.Tint(hsl);
		return colors[(x,y,p)] = new Vector3(value.x,value.y,value.z);
	}

	Floors.Layer CornerFloor( int x,int y,int plane )
	{
		int id = Tile(x,y,plane).Underlay;
		if ( id == 0 ) id = Tile(x-1,y,plane).Underlay;
		if ( id == 0 ) id = Tile(x,y-1,plane).Underlay;
		if ( id == 0 ) id = Tile(x-1,y-1,plane).Underlay;
		return mount.Floors.Under.GetValueOrDefault(id);
	}

	// SceneGraph.addGlPlainTile. Nonnegative indices refer to the painted
	// outline. Negative indices encode transparent control points on a 5x5 grid.
	static readonly int[][] FadeTriangles =
	[
		[], [-15,-23,2,-23,0,2], [0,-3,-25,-25,1,0], [2,1,-21,-21,-3,2],
		[3,-21,0], [2,-25,3], [3,-5,-25,-25,0,3], [1,-5,-21,-21,2,1],
		[3,-1,4], [-9,-15,4,-9,4,3,-9,3,2,-9,2,1,-9,1,-3],
		[2,-21,3,3,-21,4,4,-21,0], [3,-11,0,3,2,-11,2,-15,-11,2,1,-15]
	];

	// RT4 SceneGraph.overlayEdgeLookup. A third flag adds a midpoint to the fan.
	static readonly int[] EdgeLookup = [1,1,1,1,4,1,1,5,6,1,5,0,7,0,4,1,7,2,1,1,6,1,1,3,6,1,7,0,0,6,7,0,1,7,6,1,1,1,5,4,3,2,1,1,0,4,1,5];
	static readonly bool[][] Exclude =
	[
		[true,true,true], [false,false], [false,true], [true,false],
		[false,true,true], [true,false,true], [false,true,false], [true,false,false]
	];

	static int Key( Floors.Layer layer ) => ((layer.Texture+1)<<16) + layer.Scale;

	public bool HasFloor(int x,int y,int plane,float z,bool contour)
	{
		var tile = Tile(x,y,plane);
		if ( tile.Overlay==0 ? tile.Underlay==0 :
			!mount.Floors.Over.TryGetValue(tile.Overlay,out var top) ||
			(top.Rgb==0xff00ff && top.Texture<0) || (tile.Shape!=0 && tile.Underlay==0) ) return false;
		float center = Height(x+0.5f,y+0.5f,plane-1);
		for ( int a=x; a<=x+1; a++ )
		for ( int b=y; b<=y+1; b++ )
		{
			float delta=contour ? Tile(a,b,plane-1).Height-center : 0;
			if ( Math.Abs(z+(delta-Tile(a,b,plane).Height)*Unit)>0.01f ) return false;
		}
		return true;
	}

	public void Ground( HdBatch batch,HdBatch liquid,int p )
	{
		// RT4 GlTile.addVertex retains the higher shared boundary even when the
		// other face samples the seabed. Resolve before emitting collision as well.
		var shoreVertices = new HashSet<(int,int)>();
		if ( p<0 )
		for ( int sx=-1; sx<=64; sx++ )
		for ( int sy=-1; sy<=64; sy++ )
		{
			var ground = Tile(sx,sy,0);
			bool water = mount.Floors.Over.TryGetValue(ground.Overlay,out var over) &&
				mount.Floors.Effects.GetValueOrDefault(over.Texture)==4;
			if ( water && ground.Shape==0 ) continue;
			// Match actual land vertices, including corners on neighbouring tiles.
			var outline = Overlay[water ? ground.Shape : 0];
			for ( int k=0; k<outline.Length; k+=2 )
			{
				int a=outline[k], b=outline[k+1];
				for ( int turn=0; turn<ground.Rotation; turn++ ) (a,b)=(b,128-a);
				shoreVertices.Add((sx*128+a,sy*128+b));
			}
		}
		for ( int x = 0; x < 64; x++ )
		for ( int y = 0; y < 64; y++ )
		{
			var tile = Tile(x,y,p);
			if ( tile.Overlay == 0 && tile.Underlay == 0 ) continue;
			bool hasOverlay = mount.Floors.Over.TryGetValue(tile.Overlay,out var top);
			if ( p<0 )
			{
				// Underwater maps also contain land. Coincident land must only be emitted once.
				var surface = Tile(x,y,0);
				bool wet = mount.Floors.Over.TryGetValue(surface.Overlay,out var cover) &&
					mount.Floors.Effects.GetValueOrDefault(cover.Texture)==4;
				if ( !wet ) continue;
				// Use the wet footprint for unpainted beds, preserving the same
				// corner material blending as the surrounding underwater tiles.
				if ( !hasOverlay || (top.Rgb==0xff00ff && top.Texture<0) )
				{
					tile.Rotation = surface.Rotation;
					tile.Shape = surface.Shape;
					hasOverlay = false;
				}
			}
			if ( tile.Overlay==0 && (p>=0 || tile.Shape==0) )
			{
				int Same(int i,int j) => Tile(x+i,y+j,p).Underlay==tile.Underlay ? 1 : -1;
				int Score(int i,int j) => Same(i,j)+Same(i,0)+Same(0,j);
				tile.Rotation = Math.Abs(Score(1,-1)-Score(-1,1)) <= Math.Abs(Score(-1,-1)-Score(1,1)) ? 0 : 1;
			}
			if ( (!hasOverlay || tile.Shape != 0) && mount.Floors.Under.TryGetValue(tile.Underlay,out var bottom) )
			{
				// RT4 emits an opaque base and ordered material passes at shared corners.
				int Plane(int i,int j) => p<0 && shoreVertices.Contains((i*128,j*128)) ? 0 : p;
				var a = CornerFloor(x,y,Plane(x,y)) ?? bottom;
				var b = CornerFloor(x+1,y,Plane(x+1,y)) ?? a;
				var c = CornerFloor(x,y+1,Plane(x,y+1)) ?? a;
				var d = CornerFloor(x+1,y+1,Plane(x+1,y+1)) ?? a;
				var outline = p<0 && !hasOverlay ? Underlay[tile.Shape] : Overlay[hasOverlay ? tile.Shape : 0];
				(int,int,int,int) keys = (Key(a),Key(b),Key(c),Key(d));
				if ( keys.Item1 == keys.Item2 && keys.Item1 == keys.Item3 && keys.Item1 == keys.Item4 )
					Polygon(a,outline,true);
				else
				{
					bool first = true;
					foreach ( var layer in new[]{a,b,c,d}.DistinctBy(Key).OrderBy(Key) )
					{
						Polygon(layer,outline,true,!first,keys);
						first = false;
					}
				}
			}
			if ( hasOverlay && (top.Rgb != 0xff00ff || top.Texture >= 0) ) Polygon( top,Underlay[tile.Shape],false );

			HdVertex FadeVertex(Floors.Layer layer,int a,int b,bool opaque)
			{
				float u=x+a/128f, v=y+b/128f;
				float h=Height(u,v,p);
				// The center of a fan lies on the selected diagonal. Bilinear height
				// would bury half the blend on a non-planar tile.
				if ( a==64 && b==64 && !hasOverlay )
					h = tile.Rotation==0 ? (Height(x,y+1,p)+Height(x+1,y,p))*0.5f :
						(Height(x,y,p)+Height(x+1,y+1,p))*0.5f;
				var normal=new Vector3(Height(u,v+1,p)-Height(u,v-1,p),Height(u-1,v,p)-Height(u+1,v,p),256).Normal;
				var tint=mount.Floors.Modulate(layer.Texture,Linear(layer.Rgb));
				return new HdVertex(Local(u,v,h),normal,new Vector2(rx*64+u,ry*64+v)*(128f/Math.Max(1,layer.Scale)),
					new Vector4(tint.x,tint.y,tint.z,opaque ? 1 : 0));
			}

			void Polygon( Floors.Layer layer,int[] shape,bool blend,bool pass = false,(int SW,int SE,int NW,int NE) keys = default )
			{
				bool water = mount.Floors.Effects.GetValueOrDefault(layer.Texture) == 4;
				float level = water && regions[(rx,ry)].Bed != null ? WaterLevel(x,y) : float.PositiveInfinity;
				var list = (water ? liquid : batch).Buffer(pass ? HdMaterial.FadeBase+layer.Texture+1 : water ? layer.Texture : HdMaterial.GroundBase+layer.Texture+1);
				var edge = blend && hasOverlay && top.Blend && top.Rgb != 0xff00ff && mount.Floors.Effects.GetValueOrDefault(top.Texture) != 4
					? Underlay[tile.Shape] : null;
				HdVertex Vertex( int k )
				{
					return At(shape[k],shape[k+1]);
				}
				HdVertex At(int a,int b)
				{
					for ( int turn = 0; turn < tile.Rotation; turn++ ) (a,b) = (b,128-a);
					float u = x+a/128f, v = y+b/128f;
					bool shore = p < 0 && shoreVertices.Contains((x*128+a,y*128+b));
					float h = Height(u,v,shore ? 0 : p);
					if ( water && Height(u,v,-1)<h ) h = Math.Min(level,h);
					int colorPlane = shore ? 0 : p;
					var normal = new Vector3( Height(u,v+1,colorPlane)-Height(u,v-1,colorPlane),
						Height(u-1,v,colorPlane)-Height(u+1,v,colorPlane),256 ).Normal;
					var tint = mount.Floors.Modulate( layer.Texture,blend ? Vector3.Lerp(
						Vector3.Lerp(Blend(x,y,colorPlane),Blend(x+1,y,colorPlane),a/128f),
						Vector3.Lerp(Blend(x,y+1,colorPlane),Blend(x+1,y+1,colorPlane),a/128f),b/128f) : Linear(layer.Rgb) );
					float opacity = 1;
					if ( pass )
					{
						int key = Key(layer);
						float south = (keys.SW >= key ? 128-a : 0)+(keys.SE >= key ? a : 0);
						float north = (keys.NW >= key ? 128-a : 0)+(keys.NE >= key ? a : 0);
						opacity = (south*(128-b)+north*b)/16384f;
					}
					if ( water )
					{
						tint = Linear(layer.WaterColor);
						float depth = h-Height(u,v,-1);
						opacity = regions[(rx,ry)].Bed == null ? 1 : Math.Clamp(depth/Math.Max(1,layer.Opacity*8),0,1);
					}
					return new HdVertex(Local(u,v,h),normal,new Vector2(rx*64+u,ry*64+v)*(water ? 0.125f : 128f/Math.Max(1,layer.Scale)),
						new Vector4(tint.x,tint.y,tint.z,opacity));
				}
				// A neighboring blendable overlay can cover a shared edge even if
				// this tile has no overlay. Collect actual transformed corners.
				Dictionary<int,int> adjacent = null;
				if ( !pass && p >= 0 && !water && (blend || tile.Shape==0 || tile.Underlay!=0) )
				{
					for ( int i = -1; i <= 1; i++ )
					for ( int j = -1; j <= 1; j++ )
					{
						var other = Tile(x+i,y+j,p);
						if ( other.Overlay==tile.Overlay ) continue;
						if ( !mount.Floors.Over.TryGetValue(other.Overlay,out var layer2) || !layer2.Blend ||
							layer2.Rgb == 0xff00ff || mount.Floors.Effects.GetValueOrDefault(layer2.Texture)==4 ) continue;
						// Full overlays share an edge. Only the later RT4 material
						// should feather across it, otherwise the two gradients swap sides.
						if ( !blend && top.Blend && (layer2.Priority,layer2.WaterColor,Key(layer2))
							.CompareTo((top.Priority,top.WaterColor,Key(top)))<=0 ) continue;
						var outline = Underlay[other.Shape];
						int mask = 0;
						for ( int t = 0; t < outline.Length; t+=2 )
						{
							int a = outline[t], b = outline[t+1];
							for ( int turn = 0; turn < other.Rotation; turn++ ) (a,b) = (b,128-a);
							a += i*128; b += j*128;
							if ( (a==0 || a==128) && (b==0 || b==128) ) mask |= 1 << ((a+2*b)>>7);
						}
						if ( mask == 0 ) continue;
						adjacent ??= new();
						adjacent[other.Overlay] = mask | adjacent.GetValueOrDefault(other.Overlay);
					}
				}
				HdVertex Control(int index)
				{
					int a=index>=0 ? edge[index*2] : (-1-index)%5*32;
					int b=index>=0 ? edge[index*2+1] : (-1-index)/5*32;
					for ( int turn=0; turn<tile.Rotation; turn++ ) (a,b)=(b,128-a);
					return FadeVertex(top,a,b,index>=0);
				}
				// The shared edge may be covered only up to its midpoint. Corner
				// interpolation alone produces hard triangles at partial shores.
				void Fan(int id,int mask,Vector3 a,Vector3 b,Vector3 c)
				{
					var neighbor = mount.Floors.Over[id];
					var fade = batch.Buffer(HdMaterial.OverlayBase+neighbor.Texture+1);
					var center = FadeVertex(neighbor,64,64,false);
					HdVertex Corner(int i) => FadeVertex(neighbor,i%2*128,i/2*128,(mask&(1<<i))!=0);
					void Edge(int u,int v,int dx,int dy,int side)
					{
						if ( (mask&((1<<u)|(1<<v)))==0 ) return;
						var other = Tile(x+dx,y+dy,p);
						var flags = Exclude[other.Overlay==id ? EdgeLookup[other.Shape*4+((other.Rotation+side)&3)] : 0];
						var start = Corner(u);
						var end = Corner(v);
						if ( flags.Length==2 )
							ProjectFade(fade,a,b,c,center,start,end);
						else
						{
							var mid = FadeVertex(neighbor,64+64*dx,64+64*dy,!flags[2]);
							if ( start.Packed.a>0 || mid.Packed.a>0 ) ProjectFade(fade,a,b,c,center,start,mid);
							if ( end.Packed.a>0 || mid.Packed.a>0 ) ProjectFade(fade,a,b,c,center,mid,end);
						}
					}
					Edge(3,2,0,1,2);
					Edge(2,0,-1,0,3);
					Edge(0,1,0,-1,0);
					Edge(1,3,1,0,1);
				}
				// Split only full edges meeting a raised midpoint on the adjacent bank.
				void Bed(HdVertex a,HdVertex b,HdVertex c)
				{
					for ( int side=0; side<3; side++ )
					{
						var delta = (b.Position-a.Position)/Unit;
						if ( Math.Abs(delta.x)+Math.Abs(delta.y)==128 && (delta.x==0 || delta.y==0) )
						{
							var mid = (a.Position+b.Position)/(2*Unit);
							int u=(int)MathF.Round(mid.y), v=(int)MathF.Round(-mid.x);
							if ( shoreVertices.Contains((u,v)) && Height(u/128f,v/128f,0)!=mid.z )
							{
								u-=x*128; v-=y*128;
								for ( int turn=0; turn<tile.Rotation; turn++ ) (u,v)=(128-v,u);
								var m=At(u,v);
								Bed(a,m,c);
								Bed(m,b,c);
								return;
							}
						}
						(a,b,c)=(b,c,a);
					}
					list.Add(a); list.Add(b); list.Add(c);
					if ( !pass ) batch.Contact(a.Position,b.Position,c.Position,SurfaceRules.Global(layer.Texture),true,0);
				}
				var first = Vertex(0);
				var prev = Vertex(2);
				for ( int k = 4; k < shape.Length; k += 2 )
				{
					var next = Vertex(k);
					if ( p<0 && edge==null ) { Bed(first,prev,next); prev=next; continue; }
					list.Add(first); list.Add(prev); list.Add(next);
					if ( water || p > 0 && !pass )
					{
						HdVertex Below(HdVertex v) { v.Normal = -v.Normal; return v; }
						list.Add(Below(next)); list.Add(Below(prev)); list.Add(Below(first));
					}
					if ( pass ) { prev = next; continue; }
					if ( edge != null )
					{
						var fade = batch.Buffer(HdMaterial.OverlayBase+top.Texture+1);
						var controls = FadeTriangles[tile.Shape];
						for ( int n=0; n<controls.Length; n+=3 )
							ProjectFade(fade,first.Position,prev.Position,next.Position,
								Control(controls[n]),Control(controls[n+1]),Control(controls[n+2]));
					}
					if ( adjacent != null )
						foreach ( var (id,mask) in adjacent ) Fan(id,mask,first.Position,prev.Position,next.Position);
					var rule = SurfaceRules.Global(layer.Texture);
					batch.Contact(first.Position,prev.Position,next.Position,rule,!water,0);
					if ( p > 0 && !water && rule.Solid != 0 )
						batch.Collision(next.Position,prev.Position,first.Position,rule.Surface ?? 0);
					prev = next;
				}
			}
		}
	}

	// Clip each RT4 fade to the actual terrain fan. Bilinear heights put
	// controls above or below the rendered plane on steep, twisted tiles.
	static void ProjectFade(List<HdVertex> output,Vector3 a,Vector3 b,Vector3 c,HdVertex x,HdVertex y,HdVertex z)
	{
		var normal = Vector3.Cross(b-a,c-a);
		if ( Math.Abs(normal.z)<0.0001f ) return;
		Span<HdVertex> scratch = stackalloc HdVertex[16];
		scratch[0]=x;
		scratch[1]=y;
		scratch[2]=z;
		int count=3, start=0;
		for ( int edge=0; edge<3; edge++ )
		{
			var from = edge==0 ? a : edge==1 ? b : c;
			var to = edge==0 ? b : edge==1 ? c : a;
			float Side(Vector3 p) => Vector3.Cross(to-from,p-from).z*Math.Sign(normal.z);
			int dest=8-start, next=0;
			var prev=scratch[start+count-1];
			float last=Side(prev.Position);
			for ( int i=0; i<count; i++ )
			{
				var cur=scratch[start+i];
				float value=Side(cur.Position);
				if ( value*last<0 )
				{
					float t=last/(last-value);
					scratch[dest+next++]=new HdVertex(Vector3.Lerp(prev.Position,cur.Position,t),
						Vector3.Lerp(prev.Normal,cur.Normal,t).Normal,Vector2.Lerp(prev.UV,cur.UV,t),
						prev.Surface+(cur.Surface-prev.Surface)*t);
				}
				if ( value>=0 ) scratch[dest+next++]=cur;
				prev=cur;
				last=value;
			}
			if ( next<3 ) return;
			start=dest;
			count=next;
		}
		for ( int i=start; i<start+count; i++ )
		{
			ref var p=ref scratch[i].Position;
			p.z-=Vector3.Dot(p-a,normal)/normal.z;
		}
		for ( int i=2; i<count; i++ )
		{
			if ( Vector3.Cross(scratch[start+i-1].Position-scratch[start].Position,
				scratch[start+i].Position-scratch[start].Position).LengthSquared<0.00001f ) continue;
			output.Add(scratch[start]);
			output.Add(scratch[start+i-1]);
			output.Add(scratch[start+i]);
		}
	}
}
