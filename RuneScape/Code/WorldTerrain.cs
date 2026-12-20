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
	static readonly int[][] Underlay =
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

	static Vector3 Linear( int rgb ) => new( MathF.Pow((rgb>>16&255)/255f,2.2f),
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

	static int Key( Floors.Layer layer ) => ((layer.Texture+1)<<16) + layer.Scale;

	public void Ground( HdBatch batch,int p )
	{
		for ( int x = 0; x < 64; x++ )
		for ( int y = 0; y < 64; y++ )
		{
			var tile = Tile(x,y,p);
			if ( tile.Overlay == 0 && tile.Underlay == 0 ) continue;
			bool hasOverlay = mount.Floors.Over.TryGetValue(tile.Overlay,out var top);
			if ( (!hasOverlay || tile.Shape != 0) && mount.Floors.Under.TryGetValue(tile.Underlay,out var bottom) )
			{
				// Blend the four floor samples in one opaque pass so transparent
				// overlay order cannot expose square patches at path edges.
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
					var layers = new[] { Key(a),Key(b),Key(c),Key(d) }.Distinct().OrderBy(k => k).ToArray();
					Polygon(a,outline,true,layers,keys);
				}
			}
			if ( hasOverlay && (top.Rgb != 0xff00ff || top.Texture >= 0) ) Polygon( top,Underlay[tile.Shape],false );

			void Polygon( Floors.Layer layer,int[] shape,bool blend,int[] layers = null,(int SW,int SE,int NW,int NE) keys = default )
			{
				bool water = mount.Floors.Effects.GetValueOrDefault(layer.Texture) == 4;
				var list = layers == null ? batch.Buffer(layer.Texture) : batch.Ground(layers);
				var edge = blend && hasOverlay && top.Blend && top.Rgb != 0xff00ff && mount.Floors.Effects.GetValueOrDefault(top.Texture) != 4
					? Underlay[tile.Shape] : null;
				HdVertex Vertex( int k )
				{
					int a = shape[k], b = shape[k+1];
					for ( int turn = 0; turn < tile.Rotation; turn++ ) (a,b) = (b,128-a);
					float u = x+a/128f, v = y+b/128f;
					bool shore = p < 0 && blend && hasOverlay && (ShoreMask[tile.Shape] & (1 << (k/2))) != 0;
					float h = Height(u,v,shore ? 0 : p);
					var normal = new Vector3( Height(u,v+1,p)-Height(u,v-1,p), Height(u-1,v,p)-Height(u+1,v,p),256 ).Normal;
					var tint = mount.Floors.Modulate( layer.Texture,blend ? Vector3.Lerp(
						Vector3.Lerp(Blend(x,y,p),Blend(x+1,y,p),a/128f),
						Vector3.Lerp(Blend(x,y+1,p),Blend(x+1,y+1,p),a/128f),b/128f) : Linear(layer.Rgb) );
					float opacity = 1;
					Vector4 weights = default;
					if ( layers != null )
					{
						float Weight( int index )
						{
							if ( index >= layers.Length ) return 0;
							int key = layers[index];
							float south = (keys.SW == key ? 128-a : 0)+(keys.SE == key ? a : 0);
							float north = (keys.NW == key ? 128-a : 0)+(keys.NE == key ? a : 0);
							return (south*(128-b)+north*b)/16384f;
						}
						weights = new(Weight(0),Weight(1),Weight(2),Weight(3));
					}
					if ( water )
					{
						tint = Linear(layer.WaterColor);
						float depth = h-Height(u,v,-1);
						opacity = regions[(rx,ry)].Bed == null ? 1 : Math.Clamp(depth/Math.Max(1,layer.Opacity*8),0,1);
					}
					return new HdVertex(Local(u,v,h),normal,new Vector2(rx*64+u,ry*64+v)*(layers != null ? 1 : water ? 0.125f : 128f/Math.Max(1,layer.Scale)),
						new Vector4(tint.x,tint.y,tint.z,opacity)) { Mix = weights };
				}
				// A neighboring blendable overlay can cover a shared edge even if
				// this tile has no overlay. Collect actual transformed corners.
				Dictionary<int,int> adjacent = null;
				if ( blend && p >= 0 && !hasOverlay )
				{
					for ( int i = -1; i <= 1; i++ )
					for ( int j = -1; j <= 1; j++ )
					{
						var other = Tile(x+i,y+j,p);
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
				var first = Vertex(0);
				var prev = Vertex(2);
				for ( int k = 4; k < shape.Length; k += 2 )
				{
					var next = Vertex(k);
					list.Add(first); list.Add(prev); list.Add(next);
					if ( edge != null )
					{
						// Blend the shared boundary out across the complementary
						// polygon, using the overlay's own texture scale and tint.
						var fade = batch.Buffer(HdMaterial.BlendBase+top.Texture+1);
						var rgb = mount.Floors.Modulate(top.Texture,Linear(top.Rgb));
						void Edge( HdVertex vertex,int index )
						{
							bool shared = false;
							for ( int j = 0; j < edge.Length; j += 2 )
								if ( edge[j] == shape[index] && edge[j+1] == shape[index+1] ) shared = true;
							vertex.Surface = new Vector4(rgb.x,rgb.y,rgb.z,shared ? 1 : 0);
							vertex.UV *= (layers == null ? (float)layer.Scale : 128f)/Math.Max(1,top.Scale);
							fade.Add(vertex);
						}
						Edge(first,0); Edge(prev,k-2); Edge(next,k);
					}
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
							int bit = 1 << ((dx+dy*2)>>7);
							vertex.Surface = new Vector4(tint.x,tint.y,tint.z,(mask&bit)!=0 ? 1 : 0);
							vertex.UV *= (layers == null ? (float)layer.Scale : 128f)/Math.Max(1,neighbor.Scale);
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
