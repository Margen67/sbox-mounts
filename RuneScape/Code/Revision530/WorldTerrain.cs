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

	// SceneGraph.OVERLAY_TRIANGLE_FLAGS is indexed by vertex, before rotation.
	static readonly int[] ShoreMask = [0,5,9,12,3,6,9,24,6,29,30,30];

	public static float Unit => RuneNpc.Size*42.5f/128;
	public static float TileSize => 128*Unit;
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

	internal static Vector3 Linear( int rgb ) => new( MathF.Pow((rgb>>16&255)/255f,2.2f),
		MathF.Pow((rgb>>8&255)/255f,2.2f),MathF.Pow((rgb&255)/255f,2.2f) );

	readonly Dictionary<(int,int,int),Vector3> colors = new();
	Vector3 Blend( int x,int y,int p )
	{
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

	static int Key( Floors.Layer layer ) => ((layer.Texture+1)<<16) + layer.Scale;

	public void Ground( HdBatch batch,HdBatch liquid,int p )
	{
		// RT4 GlTile.addVertex retains the higher shared boundary even when the
		// other face samples the seabed. Resolve before emitting collision as well.
		var shoreVertices = new HashSet<(int,int)>();
		if ( p<0 )
		for ( int sx=-1; sx<=64; sx++ )
		for ( int sy=-1; sy<=64; sy++ )
		{
			var bed = Tile(sx,sy,p);
			if ( bed.Overlay==0 || bed.Shape==0 ) continue;
			var outline = Overlay[bed.Shape];
			for ( int k=0; k<outline.Length; k+=2 )
			{
				if ( (ShoreMask[bed.Shape] & (1<<(k/2)))==0 ) continue;
				int a=outline[k], b=outline[k+1];
				for ( int turn=0; turn<bed.Rotation; turn++ ) (a,b)=(b,128-a);
				shoreVertices.Add((sx*128+a,sy*128+b));
			}
		}
		for ( int x = 0; x < 64; x++ )
		for ( int y = 0; y < 64; y++ )
		{
			var tile = Tile(x,y,p);
			if ( tile.Overlay == 0 && tile.Underlay == 0 ) continue;
			if ( p<0 )
			{
				// Underwater maps also contain land. Coincident land must only be emitted once.
				var surface = Tile(x,y,0);
				bool wet = mount.Floors.Over.TryGetValue(surface.Overlay,out var cover) &&
					mount.Floors.Effects.GetValueOrDefault(cover.Texture)==4;
				if ( !wet ) continue;
			}
			if ( tile.Overlay==0 )
			{
				int Same(int i,int j) => Tile(x+i,y+j,p).Underlay==tile.Underlay ? 1 : -1;
				int Score(int i,int j) => Same(i,j)+Same(i,0)+Same(0,j);
				tile.Rotation = Math.Abs(Score(1,-1)-Score(-1,1)) <= Math.Abs(Score(-1,-1)-Score(1,1)) ? 0 : 1;
			}
			bool hasOverlay = mount.Floors.Over.TryGetValue(tile.Overlay,out var top);
			if ( (!hasOverlay || tile.Shape != 0) && mount.Floors.Under.TryGetValue(tile.Underlay,out var bottom) )
			{
				// RT4 emits an opaque base and ordered material passes at shared corners.
				var a = CornerFloor(x,y,p) ?? bottom;
				var b = CornerFloor(x+1,y,p) ?? a;
				var c = CornerFloor(x,y+1,p) ?? a;
				var d = CornerFloor(x+1,y+1,p) ?? a;
				var outline = Overlay[hasOverlay ? tile.Shape : 0];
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
				var list = (water ? liquid : batch).Buffer(pass ? HdMaterial.BlendBase+layer.Texture+1 : water || layer.Texture<0 ? layer.Texture : HdMaterial.GroundBase+layer.Texture+1);
				var edge = blend && hasOverlay && top.Blend && top.Rgb != 0xff00ff && mount.Floors.Effects.GetValueOrDefault(top.Texture) != 4
					? Underlay[tile.Shape] : null;
				HdVertex Vertex( int k )
				{
					int a = shape[k], b = shape[k+1];
					for ( int turn = 0; turn < tile.Rotation; turn++ ) (a,b) = (b,128-a);
					float u = x+a/128f, v = y+b/128f;
					bool shore = p < 0 && shoreVertices.Contains((x*128+a,y*128+b));
					float h = Height(u,v,shore ? 0 : p);
					var normal = new Vector3( Height(u,v+1,p)-Height(u,v-1,p), Height(u-1,v,p)-Height(u+1,v,p),256 ).Normal;
					var tint = mount.Floors.Modulate( layer.Texture,blend ? Vector3.Lerp(
						Vector3.Lerp(Blend(x,y,p),Blend(x+1,y,p),a/128f),
						Vector3.Lerp(Blend(x,y+1,p),Blend(x+1,y+1,p),a/128f),b/128f) : Linear(layer.Rgb) );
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
				if ( blend && !pass && p >= 0 && !water )
				{
					for ( int i = -1; i <= 1; i++ )
					for ( int j = -1; j <= 1; j++ )
					{
						var other = Tile(x+i,y+j,p);
						if ( other.Overlay==tile.Overlay ) continue;
						if ( !mount.Floors.Over.TryGetValue(other.Overlay,out var layer2) || !layer2.Blend ||
							layer2.Rgb == 0xff00ff || mount.Floors.Effects.GetValueOrDefault(layer2.Texture)==4 ) continue;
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
				if ( !pass && edge != null )
				{
					var fade = batch.Buffer(HdMaterial.BlendBase+top.Texture+1);
					foreach ( int index in FadeTriangles[tile.Shape] )
					{
						int a=index>=0 ? edge[index*2] : (-1-index)%5*32;
						int b=index>=0 ? edge[index*2+1] : (-1-index)/5*32;
						for ( int turn=0; turn<tile.Rotation; turn++ ) (a,b)=(b,128-a);
						fade.Add(FadeVertex(top,a,b,index>=0));
					}
				}
				// Adjacent overlays fade to a transparent tile center. On partial
				// tiles restrict the falloff to the uncovered polygon.
				if ( adjacent!=null && !hasOverlay )
				{
					foreach ( var (id,mask) in adjacent )
					{
						var neighbor=mount.Floors.Over[id];
						var fade=batch.Buffer(HdMaterial.BlendBase+neighbor.Texture+1);
						var center=FadeVertex(neighbor,64,64,false);
						HdVertex Corner(int i) => FadeVertex(neighbor,i%2*128,i/2*128,(mask&(1<<i))!=0);
						int[] order=[3,2,0,1,3];
						for(int i=0;i<4;i++)
						{
							if ((mask&((1<<order[i])|(1<<order[i+1])))==0) continue;
							fade.Add(center); fade.Add(Corner(order[i])); fade.Add(Corner(order[i+1]));
						}
					}
					adjacent=null;
				}
				var first = Vertex(0);
				var prev = Vertex(2);
				for ( int k = 4; k < shape.Length; k += 2 )
				{
					var next = Vertex(k);
					list.Add(first); list.Add(prev); list.Add(next);
					if ( pass ) { prev = next; continue; }
					if ( adjacent != null )
					foreach ( var (id,mask) in adjacent )
					{
						var neighbor = mount.Floors.Over[id];
						var tint = mount.Floors.Modulate(neighbor.Texture,Linear(neighbor.Rgb));
						var fade = batch.Buffer(HdMaterial.BlendBase+neighbor.Texture+1);
						void Corner( HdVertex vertex,int index )
						{
							int dx = shape[index], dy = shape[index+1];
							for ( int turn = 0; turn < tile.Rotation; turn++ ) (dx,dy) = (dy,128-dx);
							float south = ((mask&1)!=0 ? 128-dx : 0)+((mask&2)!=0 ? dx : 0);
							float north = ((mask&4)!=0 ? 128-dx : 0)+((mask&8)!=0 ? dx : 0);
							float coverage = (south*(128-dy)+north*dy)/16384f;
							vertex.Surface = new Vector4(tint.x,tint.y,tint.z,coverage);
							vertex.UV *= (float)layer.Scale/Math.Max(1,neighbor.Scale);
							fade.Add(vertex);
						}
						Corner(first,0); Corner(prev,k-2); Corner(next,k);
					}
					if ( !water ) batch.Collision(first.Position,prev.Position,next.Position,
						SurfaceRules.Floor(layer.Texture));
					prev = next;
				}
			}
		}
	}
}
