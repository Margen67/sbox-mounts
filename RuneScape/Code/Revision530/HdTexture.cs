namespace RuneScape;

// RT4 texture graphs use 12 fractional bits. Evaluate at the HD provider's
// native resolution and keep dependency samples separate from display gamma.
internal sealed class HdTexture( Cache530 cache, Floors floors )
{
	internal sealed class Op
	{
		public int Kind;
		public readonly List<(int X,int Y,int X2,int Y2,int Color)> Lines = new();
		public int[] Inputs, Stops, Amplitudes;
		public Dictionary<int,int> Fields = new();
		public int V( int key, int fallback = 0 ) => Fields.GetValueOrDefault( key, fallback );
		public Op( Buffer530 r )
		{
			r.Byte();
			Kind = r.Byte();
			r.Byte();
			for ( int i = r.Byte(); i > 0; i-- )
			{
				int f = r.Byte();
				if ( Kind == 29 && f == 0 )
				{
					for ( int count = r.Byte(); count > 0; count-- )
					{
						if ( r.Byte() != 0 ) throw new NotSupportedException("Shape operation");
						Lines.Add(((short)r.Short(),(short)r.Short(),(short)r.Short(),(short)r.Short(),r.Byte()<<16 | r.Short()));
						r.Byte();
					}
				}
				else if ( Kind is 8 or 10 )
				{
					Fields[f] = r.Byte();
					if ( Kind == 10 && Fields[f] != 0 ) throw new NotSupportedException( "Gradient preset" );
					int count = r.Byte();
					Stops = new int[count*2];
					for ( int k = 0; k < count; k++ )
					{
						Stops[2*k] = r.Short();
						Stops[2*k+1] = Kind == 8 ? r.Short() : (r.Byte()<<16 | r.Short());
					}
				}
				else if ( Kind == 34 && f == 2 )
				{
					Fields[f] = (short)r.Short();
					if ( Fields[f] < 0 ) Amplitudes = r.Shorts( V(1,4) ).Select( x => (int)(short)x ).ToArray();
				}
				else Fields[f] = (Kind,f) switch
				{
					(1,0) => r.Byte()<<16 | r.Short(),
					(12,2 or >=4) => 0,
					(17,0) => (short)r.Short(),
					(17,_) => (sbyte)r.Byte(),
					(14,0) or (16,2) or (11,_) or (27,1) or (28,>=1 and <=5 or 7 or 8) or (4,>=2) or (6 or 30,0 or 1) or (15,2)
						or (19 or 36 or 39 or 18,0) or (32,_) or (38,1 or 3 or 4) => r.Short(),
					_ => r.Byte()
				};
			}
			int inputs = Kind switch
			{
				<=4 or 12 or 13 or 14 or 15 or 16 or 18 or 27 or 28 or 29 or 34 or 36 or 38 or 39 => 0,
				7 => 2, 19 or 21 => 3, _ => 1
			};
			Inputs = r.Take( inputs ).Select( x => (int)x ).ToArray();
		}
	}
	public Op[] Graph( int id, out Buffer530 r )
	{
		r = cache.File( 9,id,0 );
		var ops = new Op[r.Byte()];
		for ( int i = 0; i < ops.Length; i++ ) ops[i] = new( r );
		return ops;
	}

	// java.util.Random and RT4's bounded randomInt.
	sealed class Sequence( int seed )
	{
		long state = seed ^ 0x5deece66dL;
		public int Next( int bound )
		{
			if ( bound <= 0 ) return 0;
			while ( true )
			{
				state = unchecked( state * 0x5deece66dL + 11 ) & 0xffffffffffffL;
				int v = unchecked( (int)(state >> 16) );
				if ( (bound & (bound-1)) == 0 ) return (int)(((long)(uint)v * bound) >> 32);
				if ( v < unchecked( (int)(int.MinValue - 4294967296L % bound) ) )
					return ((v >> 31) & (bound-1)) + (v + (int)((uint)v >> 31)) % bound;
			}
		}
	}

	static int[] Permutation( int seed )
	{
		var rng = new Sequence( seed );
		var p = new int[512];
		for ( int i = 0; i < 255; i++ ) p[i] = i;
		for ( int j = 255; j > 0; j-- )
		{
			int k = rng.Next( j );
			(p[j],p[k]) = (p[k],p[j]);
			p[256+j] = p[j];
		}
		return p;
	}

	static int Mix( int a, int b, int t ) => a + ((b-a)*t >> 12);
	static int Fade( int x )
	{
		int t = x*x >> 12;
		return ((t*x >> 12) * (6*t - 15*x + 40960)) >> 12;
	}

	static int Perlin( int[] p, int x, int y, int sx, int sy, int[] amplitudes, bool normalize )
	{
		int total = 0;
		int Dot( int i, int j, int a, int b )
		{
			int hash = p[p[j&255]+(i&255)];
			return ((hash&1)==0 ? a : -a) + ((hash&2)==0 ? b : -b);
		}
		foreach ( int amplitude in amplitudes )
		{
			int u = x*sx, v = y*sy;
			int a = u >> 12, b = v >> 12, c = a+1 >= sx ? 0 : a+1, d = b+1 >= sy ? 0 : b+1;
			u &= 4095; v &= 4095;
			int l = Mix( Dot(a,b,u,v), Dot(c,b,u-4096,v), Fade(u) );
			int h = Mix( Dot(a,d,u,v-4096), Dot(c,d,u-4096,v-4096), Fade(u) );
			if ( Math.Abs( amplitude ) > 8 ) total += Mix( l,h,Fade(v) ) * amplitude >> 12;
			sx *= 2; sy *= 2;
		}
		return normalize ? 2048 + (total >> 1) : total;
	}

	public static int[] LightNoise()
	{
		var p = Permutation( 35 );
		int[] amps = [4096,1638,655,261];
		return Enumerable.Range(0,2048).Select( i => Perlin(p,2*i,0,8,8,amps,true) ).ToArray();
	}

	static int Cells( Op op, int[] p, int[] offsets, int x, int y )
	{
		int sx = op.V(5,op.V(0,5)), sy = op.V(6,op.V(0,5));
		int xx = x*sx+2048, yy = y*sy+2048;
		Span<int> near = stackalloc int[4];
		near.Fill( int.MaxValue );
		for ( int j = (yy>>12)-1; j <= (yy>>12)+1; j++ )
		for ( int i = (xx>>12)-1; i <= (xx>>12)+1; i++ )
		{
			int k = 2*p[((i>=sx ? i-sx : i)+p[(j>=sy ? j-sy : j)&255])&255];
			int dx = Math.Abs( xx-offsets[k]-4096*i ), dy = Math.Abs( yy-offsets[k+1]-4096*j );
			int dist = op.V(4,1) switch
			{
				1 => (dx*dx+dy*dy)>>12, 2 => dx+dy, 3 => Math.Max(dx,dy),
				4 => (int)Math.Pow( Math.Sqrt(dx)+Math.Sqrt(dy),2 ),
				5 => (int)(64*Math.Sqrt(Math.Sqrt(dx*dx+dy*dy))),
				_ => (int)Math.Sqrt(dx*dx+dy*dy)
			};
			for ( int n = 0; n < 4; n++ ) if ( dist < near[n] ) (dist,near[n]) = (near[n],dist);
		}
		return op.V(3,2) switch { 0 => near[0], 1 => near[1], 3 => near[2], 4 => near[3], _ => near[1]-near[0] };
	}

	// RidgedNoiseTexture uses a 64-cubed volume. Store the slices vertically
	// so the same shader also works on hosts without runtime volume uploads.
	public static byte[] Water(bool waterfall=false)
	{
		var p = Permutation(waterfall ? 12 : 8);
		var weights = Enumerable.Range(0,5).Select(i=>(int)(Math.Pow(0.45f,i)*4096)).ToArray();
		var output = new byte[64*66*64*4];
		int gain = (int)(Math.Pow(0.5,-0.1)*4096);
		for ( int z = 0; z < 64; z++ )
		for ( int y = 0; y < 64; y++ )
		for ( int x = 0; x < 64; x++ )
		{
			int weight = gain, signal = 0, total = 0;
			for ( int octave = 0; octave < 5; octave++ )
			{
				int freq = (waterfall ? 16 : 8)<<octave, vertical = (waterfall ? 2 : 8)<<octave, depth = 2<<octave;
				int a = x*freq*64, b = y*vertical*64, c = z*depth*64;
				int u = a&4095, v = b&4095, w = c&4095;
				int Dot( int i,int j,int k )
				{
					int px = ((a>>12)+i)%freq, py = ((b>>12)+j)%vertical, pz = ((c>>12)+k)%depth;
					int h = p[px+p[py+p[pz]]]&15;
					int dx = u-4096*i, dy = v-4096*j, dz = w-4096*k;
					int first = h<8 ? dx : dy, second = h<4 ? dy : h is 12 or 14 ? dx : dz;
					return ((h&1)==0 ? first : -first)+((h&2)==0 ? second : -second);
				}
				int Row( int j,int k ) => Mix(Dot(0,j,k),Dot(1,j,k),Fade(u));
				int Slice( int k ) => Mix(Row(0,k),Row(1,k),Fade(v));
				int noise = Mix(Slice(0),Slice(1),Fade(w));
				if ( waterfall ) { total += noise*weights[octave]>>12; continue; }
				int ridge = (int)(0.55f*4096)-Math.Abs(noise);
				int factor = octave == 0 ? 4096 : Math.Clamp(3*signal,0,4096);
				signal = (ridge*ridge>>12)*factor>>12;
				total += octave == 0 ? signal : weight*signal>>12;
				if ( octave != 0 ) weight = gain*weight>>12;
			}
			int value = Math.Clamp(total>>4,0,255), index = ((z*66+y+1)*64+x)*4;
			if ( waterfall )
			{
				byte sample = (byte)(127+(Math.Min(4095,Math.Abs(total))>>5));
				output[index] = output[index+1] = output[index+2] = output[index+3] = sample;
				continue;
			}
			output[index] = output[index+1] = output[index+2] = (byte)(value*3>>5);
			output[index+3] = (byte)(value>>2);
		}
		// Wrap both ends of each frame without sampling the next slice.
		const int row = 64*4;
		for ( int i=0; i<output.Length; i+=66*row )
		{
			Array.Copy(output,i+64*row,output,i,row);
			Array.Copy(output,i+row,output,i+65*row,row);
		}
		return output;
	}

	static int[] Bark( Op op, int n )
	{
		var pixels = new int[n*n];
		var random = new Sequence(op.V(0));
		int minW = n*op.V(1,1024)>>12, maxW = n*op.V(2,2048)>>12;
		int minH = n*op.V(3,409)>>12, maxH = n*op.V(4,819)>>12;
		int corner = n/8*op.V(5,1024)>>12;
		if ( minW <= 0 || maxH < 2 ) return pixels;
		void Draw( int left,int top,int width,int height )
		{
			int light = 4096-random.Next(op.V(8,1024));
			int radius = corner-random.Next(corner*op.V(7,1024)>>12);
			int rw = Math.Min(radius,width/2), rh = Math.Min(radius,height/2);
			for ( int y = 0; y < height; y++ )
			for ( int x = 0; x < width; x++ )
			{
				int u = Math.Min(x,width-1-x), v = Math.Min(y,height-1-y);
				int a = u < rw ? light*u/rw : light, b = v < rh ? light*v/rh : light;
				pixels[(top+y)*n+((left+x)&(n-1))] = u < rw && v < rh && op.V(6)==0 ? a*b>>12 : Math.Min(a,b);
			}
		}
		var prev = new List<(int Left,int Right,int Bottom)>();
		int origin = 0, last = 0;
		int Wrap( int x ) => x < 0 ? x+n : x > n ? x-n : x;
		int Find( int start,int pos )
		{
			for ( int i = 0; i < prev.Count; i++ )
			{
				int j = (start+i)%prev.Count;
				if ( pos >= prev[j].Left && pos <= prev[j].Right ) return j;
			}
			return 0;
		}
		for ( int row = 0; row < n*2; row++ )
		{
			int shift = origin-last, cursor = Find(0,Wrap(shift));
			bool done = true;
			var current = new List<(int,int,int)>();
			for ( int x = 0; x < n; )
			{
				int end = Math.Min(x+minW+random.Next(maxW-minW),n), height = minH+random.Next(maxH-minH);
				int top = 0;
				if ( prev.Count > 0 )
				{
					int a = Wrap(shift+x), b = Wrap(shift+end), next = Find(cursor,b);
					int span = (next+prev.Count-cursor)%prev.Count;
					for ( int i = 0; i <= span; i++ ) top = Math.Max(top,prev[(cursor+i)%prev.Count].Bottom);
					for ( int i = 0; i <= span; i++ )
					{
						var band = prev[(cursor+i)%prev.Count];
						if ( band.Bottom >= top ) continue;
						int left = b<=a && band.Left==0 ? 0 : Math.Max(a,band.Left);
						int right = b<=a && band.Left!=0 ? n : Math.Min(b,band.Right);
						Draw(last+left,band.Bottom,right-left,top-band.Bottom);
					}
					cursor = next;
				}
				if ( top+height <= n ) done = false;
				height = Math.Min(height,n-top);
				Draw(origin+x,top,end-x,height);
				current.Add((x,end,top+height));
				x = end;
			}
			if ( done ) break;
			last = origin;
			origin = random.Next(n);
			prev = current;
		}
		return pixels;
	}

	static int[] Pattern( Op op, int n )
	{
		var output = new int[n*n];
		if ( op.Kind == 38 )
		{
			var rng = new Sequence( op.V(0) );
			int spread = op.V(4,4096);
			for ( int line = 0; line < op.V(1,2000); line++ )
			{
				double angle = ((op.V(3)-spread/2+rng.Next(spread))>>4 & 255)*Math.Tau/255;
				int x = rng.Next(n), y = rng.Next(n);
				int x1 = x + ((int)(Math.Cos(angle)*4096)*op.V(2,16)>>12);
				int y1 = y + ((int)(Math.Sin(angle)*4096)*op.V(2,16)>>12);
				if ( x == x1 && y == y1 ) continue;
				bool steep = Math.Abs(x1-x) < Math.Abs(y1-y);
				if ( steep ) (x,y,x1,y1) = (y,x,y1,x1);
				if ( x > x1 ) (x,y,x1,y1) = (x1,y1,x,y);
				int dx = x1-x, dy = Math.Abs(y1-y), step = y1 <= y ? -1 : 1;
				int error = -dx/2, value = 2048-(rng.Next(4096)>>2);
				for ( int i = x; i < x1; i++ )
				{
					int a = i & (n-1), b = y & (n-1);
					output[steep ? b*n+a : a*n+b] = value+(i-x)*(2048/dx);
					error += dy;
					if ( error > 0 ) { error -= dx; y += step; }
				}
			}
		}
		else
		{
			int columns = op.V(0,4), rows = op.V(1,8), margin = op.V(6,81)/2;
			var rng = new Sequence(rows);
			int w = 4096/columns, h = 4096/rows;
			int Step( int size,int spread ) => size + ((((rng.Next(4096)-2048)*spread>>12)*(size/2))>>12);
			int bottom = 0;
			for ( int row = 0; row < rows; row++ )
			{
				int left = 0, shift = w*((row&1)==0 ? -op.V(4,1024) : op.V(4,1024))>>12;
				var edges = new int[columns+1];
				var values = new int[columns];
				for ( int col = 0; col < columns; col++ )
				{
					if ( col > 0 ) left += Step(w,op.V(2,409));
					edges[col] = left;
					values[col] = 4096-rng.Next(op.V(7,1024));
				}
				edges[columns] = 4096;
				int top = row == rows-1 ? 4096 : bottom + Step(h,op.V(3,204));
				for ( int y = 0; y < n; y++ )
				{
					int v = (y*4096/n+op.V(5))&4095;
					if ( v <= bottom+margin || v >= top-margin ) continue;
					for ( int x = 0; x < n; x++ )
					{
						int u = (x*4096/n+shift)&4095, c = 0;
						while ( c+1 < columns && u >= edges[c+1] ) c++;
						if ( u > edges[c]+margin && u < edges[c+1]-margin ) output[y*n+x] = values[c];
					}
				}
				bottom = top;
			}
		}
		return output;
	}

	static int Channel( int rgb, int c ) => (rgb >> (16-8*c) & 255)<<4;
	static int Ramp( Op op, int value, int c )
	{
		int[] stops = op.Stops;
		if ( stops == null || stops.Length == 0 ) return value;
		if ( stops.Length == 2 ) return op.Kind == 10 ? Channel(stops[1],c) : stops[1];
		int t = Math.Clamp(value>>4,0,256)*16;
		int j = 2;
		while ( j+2 < stops.Length && t >= stops[j] ) j += 2;
		int a = stops[j-1], b = stops[j+1];
		int w = (t-stops[j-2])*4096/Math.Max(1,stops[j]-stops[j-2]);
		if ( op.Kind == 10 ) return Mix(Channel(a,c),Channel(b,c),Math.Clamp(w,0,4096));
		if ( op.V(0) == 1 ) w = (4096-(int)(4096*Math.Cos(((w&0x1ffb)/32)*Math.Tau/255)))/2;
		if ( op.V(0) != 2 ) return Mix(a,b,w);
		int prev = j >= 4 ? stops[j-3] : 2*a-b;
		int next = j+2 < stops.Length ? stops[j+3] : 2*a-b;
		int q = w*w/4096, k = a-prev+next-b;
		return (q*((w*k)>>12)>>12) + q*(prev-a-k)/4096 + w*(b-prev)/4096 + a;
	}

	static int Combine( int mode, int a, int b ) => mode switch
	{
		1 => a+b, 2 => a-b, 3 => a*b>>12, 4 => b == 0 ? 4096 : (a<<12)/b,
		5 => 4096-((4096-a)*(4096-b)>>12),
		6 => b < 2048 ? b*a>>11 : 4096-((4096-a)*(4096-b)>>11),
		7 => a == 4096 ? 4096 : (b<<12)/(4096-a), 8 => a == 0 ? 0 : 4096-((4096-b)<<12)/a,
		9 => Math.Min(a,b), 10 => Math.Max(a,b), 11 => Math.Abs(a-b), 12 => a+b-(a*b>>11),
		_ => throw new NotSupportedException( $"Blend {mode}" )
	};

	int[] Sprite( int id, int n, bool tiled )
	{
		var r = cache.File(8,id,cache.Table(8)[id][0]);
		var data = r.Take(r.Remaining);
		int count = new Buffer530(data,data.Length-2).Short(), end = data.Length-7-count*8;
		var info = new Buffer530(data,end);
		int w = info.Short(), h = info.Short(), colors = info.Byte();
		int left = info.Shorts(count)[0], top = info.Shorts(count)[0], width = info.Shorts(count)[0], height = info.Shorts(count)[0];
		var palette = new int[colors+1];
		var pal = new Buffer530(data,end-colors*3);
		for ( int i = 1; i <= colors; i++ ) palette[i] = pal.Byte()<<16 | pal.Short();
		var pixels = new int[n*n];
		for ( int y = 0; y < n; y++ )
		for ( int x = 0; x < n; x++ )
		{
			int u = (tiled ? x%w : x*w/n)-left, v = (tiled ? y%h : y*h/n)-top;
			if ( (uint)u < width && (uint)v < height ) pixels[y*n+x] = palette[data[1+((data[0]&1)==0 ? v*width+u : u*height+v)]];
		}
		return pixels;
	}

	readonly Dictionary<int,(byte[] Rgba,byte[] Source)> images = new();
	readonly HashSet<int> active = new();
	public readonly Dictionary<int,Vector2> Scroll = new();

	public byte[] Read( int id )
	{
		if ( images.TryGetValue(id,out var image) ) return image.Rgba;
		if ( !active.Add(id) ) throw new InvalidDataException( "Texture dependency cycle" );
		try { return Render(id); }
		finally { active.Remove(id); }
	}

	byte[] Render( int id )
	{
		int n = floors.Sizes[id];
		var graph = Graph(id,out var r);
		int color = r.Byte(), alpha = r.Byte();
		r.Byte();
		bool flip = r.Byte() == 1;
		r.Skip(3);
		Scroll[id] = new Vector2((sbyte)r.Byte(),(sbyte)r.Byte())*(50f/n);
		var results = new Dictionary<(int,int),int[]>();
		int Index( int x, int y ) => (y&(n-1))*n+(x&(n-1));
		int[] Evaluate( int node, int channel )
		{
			var op = graph[node];
			int k = op.Kind;
			if ( k is 0 or 2 or 3 or 4 or 8 or 13 or 15 or 24 or 32 or 34 or 38 ) channel = 0;
			if ( results.TryGetValue((node,channel),out var old) ) return old;
			var inputs = op.Inputs.Select( (input,i) => Evaluate(input,k == 10 || k == 21 && i == 2 || k == 19 && i > 0 ? 0 : channel) ).ToArray();
			var result = new int[n*n];
			if ( k == 28 ) return results[(node,channel)] = Bark(op,n);
			if ( k == 29 )
			{
				foreach ( var line in op.Lines )
				{
					int x = line.X*n>>12, y = line.Y*n>>12, endX = line.X2*n>>12, endY = line.Y2*n>>12;
					int dx = Math.Abs(endX-x), dy = -Math.Abs(endY-y), err = dx+dy;
					while ( true )
					{
						if ( (uint)x < n && (uint)y < n ) result[y*n+x] = Channel(line.Color,channel);
						if ( x == endX && y == endY ) break;
						int twice = 2*err;
						if ( twice >= dy ) { err += dy; x += Math.Sign(endX-x); }
						if ( twice <= dx ) { err += dx; y += Math.Sign(endY-y); }
					}
				}
				return results[(node,channel)] = result;
			}
			if ( k is 4 or 38 ) return results[(node,channel)] = Pattern(op,n);
			int[] perm = null, offsets = null, amps = null, sprite = null;
			int dep = op.V(0), size = 0;
			byte[] dependency = null;
			if ( k == 36 )
			{
				Read(dep);
				size = floors.Sizes[dep];
				dependency = images[dep].Source;
			}
			if ( k is 18 or 39 ) sprite = Sprite(dep,n,k==18);
			if ( k == 15 )
			{
				perm = Permutation(op.V(1));
				var gen = new Sequence(op.V(1));
				offsets = Enumerable.Range(0,512).Select(i => gen.Next(op.V(2,2048))).ToArray();
			}
			if ( k == 34 )
			{
				perm = Permutation(op.V(4));
				amps = op.Amplitudes ?? Enumerable.Range(0,op.V(1,4)).Select(i => (int)(4096*Math.Pow(op.V(2,1638)/4096.0,i))).ToArray();
			}
			double az = op.V(1,3216)/4096.0, el = op.V(2,3216)/4096.0;
			int lx = (int)(4096*Math.Cos(el)*Math.Sin(az)), ly = (int)(4096*Math.Cos(el)*Math.Cos(az)), lz = (int)(4096*Math.Sin(el));
			for ( int y = 0; y < n; y++ )
			for ( int x = 0; x < n; x++ )
			{
				int i = y*n+x, u = x*4096/n, v = y*4096/n, a = inputs.Length > 0 ? inputs[0][i] : 0;
				int val;
				switch ( k )
				{
					case 0: val = op.V(0,255)*4096/255; break;
					case 1: val = Channel(dep,channel); break;
					case 2: val = u; break;
					case 3: val = v; break;
					case 5:
						int rx = op.V(0,1), ry = op.V(1,1), sum = 0;
						for ( int j = -ry; j <= ry; j++ )
						for ( int h = -rx; h <= rx; h++ ) sum += inputs[0][Index(x+h,y+j)];
						val = sum/((2*rx+1)*(2*ry+1)); break;
					case 6: val = Math.Min(op.V(1,4096),Math.Max(dep,a)); break;
					case 7: val = Combine(op.V(0,6),a,inputs[1][i]); break;
					case 8: case 10: val = Ramp(op,a,channel); break;
					case 9: val = inputs[0][Index(op.V(0,1)==1 ? n-1-x : x,op.V(1,1)==1 ? n-1-y : y)]; break;
					case 11: val = a*op.V(channel,4096)>>12; break;
					case 14:
						int border = op.V(0,585), extent = 2048-border;
						int du = Math.Abs(u-2048), dv = Math.Abs(v-2048);
						val = du < extent && dv < border ? 4096-du*4096/extent :
							du < border ? (dv-border)*4096/extent : dv > extent ? (du-border)*4096/extent :
							du <= extent ? 0 : 4096-dv*4096/extent;
						break;
					case 16:
						int rxCount = op.V(0,1), ryCount = op.V(1,1), line = op.V(2,204);
						int cell = ((u*rxCount>>12)-(v*ryCount>>12))&3;
						bool vertical = u%(4096/rxCount)*rxCount < line, horizontal = v%(4096/ryCount)*ryCount < line;
						val = horizontal && (cell != 1 || vertical) || vertical && cell != 0 ? 0 : 4096;
						break;
					case 12:
						int phase = dep == 0 ? (u-v)*op.V(3,1) : (int)(Math.PI*op.V(3,1)*Math.Sqrt((u-2048)*(u-2048)+(v-2048)*(v-2048))/2);
						phase &= 4095;
						val = op.V(1) switch { 0 => (int)(2048+2048*Math.Sin((phase>>4)*Math.Tau/255)), 2 => 2*(2048-Math.Abs(phase-2048)), _ => phase };
						break;
					case 17:
						double red = Evaluate(op.Inputs[0],0)[i]/4096.0, green = Evaluate(op.Inputs[0],1)[i]/4096.0, blue = Evaluate(op.Inputs[0],2)[i]/4096.0;
						double hi = Math.Max(red,Math.Max(green,blue)), lo = Math.Min(red,Math.Min(green,blue)), delta = hi-lo, light = (hi+lo)/2;
						double hue = delta == 0 ? 0 : (hi == red ? (green-blue)/delta : hi == green ? (blue-red)/delta+2 : (red-green)/delta+4)/6;
						double sat = Math.Clamp((delta == 0 ? 0 : delta/(1-Math.Abs(2*light-1)))+op.V(1)/100.0,0,1);
						light = Math.Clamp(light+op.V(2)/100.0,0,1);
						double pos = ((hue+dep/4096.0+10)*12+(channel==0 ? 0 : channel==1 ? 8 : 4))%12;
						val = (int)(4096*(light-sat*Math.Min(light,1-light)*Math.Clamp(Math.Min(pos-3,9-pos),-1,1)));
						break;
					case 27:
						int band = 4096/op.V(0,10);
						int coordinate = op.V(2) switch { 1 => u, 2 => (u+v)>>1, 3 => ((u-v)>>1)+2048, _ => v };
						val = coordinate-Math.Min(coordinate/band,op.V(0,10)-1)*band < (op.V(1,2048)*band>>12) ? 4096 : 0;
						break;
					case 13:
						int hash = u+v*57;
						hash ^= hash<<1;
						val = (4096-((unchecked((hash*hash*15731+789221)*hash+1376312589)&int.MaxValue)>>18))%4096;
						break;
					case 15: val = Cells(op,perm,offsets,u,v); break;
					case 18: case 39: val = Channel(sprite[i],channel); break;
					case 19:
						double angle = (inputs[1][i]>>4&255)*Math.Tau/255;
						int amp = inputs[2][i]*op.V(0,32768)*16>>12;
						val = inputs[0][Index(x+((int)(Math.Cos(angle)*4096)*amp>>24),y+((int)(Math.Sin(angle)*4096)*amp>>24))]; break;
					case 20:
						int nx = op.V(0,4), ny = op.V(1,4);
						val = inputs[0][Index(x%(n/nx)*nx,y%(n/ny)*ny)]; break;
					case 21: val = Mix(inputs[1][i],a,inputs[2][i]); break;
					case 22: val = 4096-a; break;
					case 24: val = (a+Evaluate(op.Inputs[0],1)[i]+Evaluate(op.Inputs[0],2)[i])/3; break;
					case 30: val = Mix(dep,op.V(1,4096),a); break;
					case 32:
						int mult = op.V(0,4096)*n*32>>12;
						int dx = mult*(inputs[0][Index(x-1,y)]-inputs[0][Index(x+1,y)])>>12;
						int dy = mult*(inputs[0][Index(x,y+1)]-inputs[0][Index(x,y-1)])>>12;
						int ax = Math.Min(255,Math.Abs(dx>>4)), ay = Math.Min(255,Math.Abs(dy>>4));
						int inv = (int)(255/Math.Sqrt(1+(ax*ax+ay*ay)/65535.0));
						val = (lx*((inv*dx)>>8)>>12)+(ly*((inv*dy)>>8)>>12)+(lz*inv>>8);
						break;
					case 34: val = Perlin(perm,u,v,op.V(5,op.V(3,4)),op.V(6,op.V(3,4)),amps,op.V(0,1)==1); break;
					case 36: val = dependency[((y*size/n)*size+x*size/n)*3+channel]<<4; break;
					default: throw new NotSupportedException( $"Texture {id}, operation {k}" );
				}
				result[i] = val;
			}
			return results[(node,channel)] = result;
		}

		var rgba = new byte[n*n*4];
		var source = new byte[n*n*3];
		for ( int c = 0; c < 4; c++ )
		{
			var values = Evaluate(c == 3 ? alpha : color,c == 3 ? 0 : c);
			for ( int y = 0; y < n; y++ )
			for ( int x = 0; x < n; x++ )
			{
				int dest = flip ? x*n+y : y*n+x;
				int value = Math.Clamp(values[y*n+n-1-x]>>4,0,255);
				if ( c < 3 )
				{
					source[dest*3+c] = (byte)Math.Clamp(values[y*n+x]>>4,0,255);
					rgba[dest*4+c] = (byte)(255*Math.Pow(value/255.0,0.7));
				}
				else rgba[dest*4+c] = (byte)(floors.Opaque.Contains(id) ? 255 :
					(rgba[dest*4]|rgba[dest*4+1]|rgba[dest*4+2]) == 0 ? 0 : value);
			}
		}
		images[id] = (rgba,source);
		return rgba;
	}
}
