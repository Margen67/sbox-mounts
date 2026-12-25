namespace RuneScape;

// Decode the revision 530 skin groups into a rigid skeleton. All transforms
// are applied in cache coordinates before converting to s&box world axes.
internal sealed partial class CacheRig( Cache530 cache, NpcDefinition npc, CatalogEntry entry = null )
{
	public readonly List<Vector3> Positions = new();
	public readonly List<int> SourceModels = new();
	public readonly List<byte> Alpha = new();
	public readonly List<int> Textures = new();
	public readonly List<(int A,int B,int C)> Mapping = new();
	public readonly Dictionary<int,Vector2[]> Projected = new();
	public readonly List<bool> Flat = new();
	public readonly List<byte> Skin = new();
	public readonly List<(int A, int B, int C, int Color)> Faces = new();
	public readonly List<(int Label, int Parent, int Pivot, Vector3 Half)> Parts =
	[
		(72,-1,72,new(6,5,4)), (73,0,74,new(6,7,5)), (55,1,56,new(5,6,5)),
		(10,0,7,new(4,3,4)), (6,3,4,new(2.6f,2.6f,4)), (3,4,2,new(4,3,2)),
		(19,0,17,new(4,3,4)), (16,6,15,new(2.6f,2.6f,4)), (14,7,13,new(4,3,2)),
		(51,1,48,new(2.5f,4,2.5f)), (47,9,45,new(2.5f,5,2.5f)),
		(67,1,66,new(2.5f,4,2.5f)), (64,11,63,new(2.5f,5,2.5f))
	];
	public bool Human { get; private set; }
	public int Bodies { get; private set; }
	public (string Name, int Id)[] Clips { get; private set; }
	readonly Dictionary<int, List<double[]>> groups = new();
	readonly Dictionary<int, (int Kind, byte[] Labels)[]> bases = new();

	Vector3 World( double[] p )
	{
		double scale = 0.34 * 125 / 128 * RuneNpc.Size;
		return new Vector3( (float)(-p[2] * scale), (float)(p[0] * scale), (float)(-p[1] * scale) ) * (npc == null ? Vector3.One : 1f / 128 * new Vector3( npc.Width, npc.Width, npc.Height ));
	}

	static double[] Mean( List<double[]> points )
	{
		var sum = new double[3];
		foreach ( var point in points )
			for ( int i = 0; i < 3; i++ ) sum[i] += point[i];
		for ( int i = 0; i < 3; i++ ) sum[i] /= points.Count;
		return sum;
	}

	public Vector3 Center( int label ) => World( Mean( groups[label] ) );

	public void Read( int model )
	{
		if ( npc == null )
		{
			if ( entry == null ) Mesh( model, Vector3.Zero );
			else
			{
				foreach ( int part in entry.Models ) Mesh( part, Vector3.Zero );
				var scale = entry.Scale;
				if ( entry.Mirror ) scale.x = -scale.x;
				for ( int i = 0; i < Positions.Count; i++ )
					Positions[i] = Positions[i] * scale + entry.Offset * (0.34f * 125 / 128 * RuneNpc.Size);
				if ( entry.Mirror )
				{
					for ( int i = 0; i < Faces.Count; i++ )
					{
						var (a,b,c,color) = Faces[i];
						Faces[i] = (a,c,b,color);
						if ( Projected.TryGetValue(i,out var coords) ) (coords[1],coords[2]) = (coords[2],coords[1]);
					}
				}
			}
			if ( entry?.Animation is not (>= 0 and < 65535) ) return;
		}
		else for ( int i = 0; i < npc.Models.Length; i++ )
			Mesh( npc.Models[i], npc.Offsets.GetValueOrDefault( i ) );

		if ( Faces.Count == 0 ) return;
		int idle = entry?.Animation ?? -1, walk = -1;
		if ( npc?.Bas >= 0 && cache.Table( 2 )[32].Contains( npc.Bas ) )
		{
			var set = cache.File( 2, 32, npc.Bas );
			// Revision 530 stores the idle/walk pair last, after optional
			// turning, movement and stance fields.
			if ( set.Remaining >= 6 ) set.Skip( set.Remaining - 6 );
			if ( set.Remaining == 6 && set.Byte() == 1 ) { idle = set.Short(); walk = set.Short(); }
		}
		Clips = npc == null ? [("idle",idle)] : [("idle",idle), ("walk",npc.Mobile ? walk : -1), ("attack",npc.Melee), ("hurt",npc.Hurt), ("death",npc.Death)];

		// BAS describes animations, not body topology. Clothing and equipment
		// can replace individual skin groups without changing the skeleton.
		bool goblin = npc?.GoblinRig == true && Parts.All(p => groups.ContainsKey(p.Label) && groups.ContainsKey(p.Pivot));
		Human = !goblin && npc != null && HumanRig();
		if ( !goblin && !Human )
		{
			Parts.Clear();
			// Animated props collapse independent particle groups to zero scale.
			// Keep their parent stationary so the next key never divides by that scale.
			if ( (npc == null || npc.ObjectNpc) && groups.Count < 255 )
				groups[-1] = [new double[3]];
			int root = groups.ContainsKey(-1) ? -1 : groups.OrderByDescending( pair => pair.Value.Count ).First().Key;
			Parts.Add( (root, -1, root, Vector3.Zero) );
		}
		Bodies = Parts.Count;
		foreach ( int label in groups.Keys.OrderBy( x => x ) )
		{
			if ( Parts.Any( part => part.Label == label ) ) continue;
			var center = Center( label );
			int parent = Enumerable.Range( 0, Bodies ).OrderBy( i => Center( Parts[i].Label ).Distance( center ) ).First();
			if ( Human ) parent = label switch
			{
				194 or 195 or 204 when Bodies > 11 && Parts[Bodies-1].Parent == 10 => Bodies-1,
				196 or 207 or 209 when Bodies > 11 && Parts[11].Parent == 9 => 11,
				17 or 18 or 21 or 60 => 9, 23 or 24 or 25 or 59 => 10,
				91 or 92 => 1, 39 or 41 or 86 => 0,
				232 or 234 or 48 => 5, 236 or 237 or 47 => 8,
				_ => parent
			};
			Parts.Add( (label, parent, label, Vector3.Zero) );
		}
		var indices = Parts.Select( (p, i) => (p.Label, Index: (byte)i) ).ToDictionary( p => p.Label, p => p.Index );
		for ( int i = 0; i < Skin.Count; i++ ) Skin[i] = indices[Skin[i]];
	}

	bool HumanRig()
	{
		int Pick( params int[] ids ) => ids.FirstOrDefault(groups.ContainsKey,-1);
		int pelvis = Pick(29,30,86,39,41,79);
		int chest = Pick(8,91,92);
		int head = Pick(1,3,2);
		int left = Pick(44,42,34,80), right = Pick(43,40,35,81);
		int shinL = Pick(31,33,83,34,32), shinR = Pick(37,36,82,35,38);
		int footL = Pick(45,48,232,234,77,32), footR = Pick(46,47,236,237,76,38);
		int armL = Pick(20,18,21), armR = Pick(26,24,25);
		int wristL = Pick(19,17,196,207,209,50), wristR = Pick(22,23,195,204,194,51);
		// Some outfits assign group 8 to a long tabard below the waist.
		if ( pelvis >= 0 && chest >= 0 && Center(chest).z <= Center(pelvis).z && pelvis != 86 )
			chest = Pick(86,91,92);
		int[] labels = [pelvis,chest,head,left,right,shinL,shinR,footL,footR,armL,armR];
		if ( labels.Contains(-1) || labels.Distinct().Count() != labels.Length ) return false;

		// Reject unrelated rigs which reuse these label numbers.
		var hips = Center(pelvis);
		if ( Center(head).z <= Center(chest).z || Center(chest).z <= hips.z ||
			Center(footL).z >= Center(shinL).z || Center(footR).z >= Center(shinR).z ||
			Center(shinL).z >= hips.z || Center(shinR).z >= hips.z ||
			Center(armL).y >= Center(armR).y || Center(left).y >= Center(right).y ) return false;

		Parts.Clear();
		Parts.AddRange([
			(pelvis,-1,pelvis,new(4,6,4)), (chest,0,Pick(30,29,86,pelvis),new(5,7,7)),
			(head,1,Pick(2,3,head),new(4,4,5)),
			(left,0,Pick(42,left),new(3,3,6)), (shinL,3,Pick(34,shinL),new(2.5f,2.5f,7)),
			(footL,4,Pick(32,footL),new(4,3,2)),
			(right,0,Pick(40,right),new(3,3,6)), (shinR,6,Pick(35,shinR),new(2.5f,2.5f,7)),
			(footR,7,Pick(38,footR),new(4,3,2)),
			(armL,1,Pick(21,60,armL),new(2,2,5)),
			(armR,1,Pick(25,59,armR),new(2,2,5))
		]);
		// Leave absent forearms off the rig instead of creating phantom hitboxes.
		if ( wristL >= 0 ) Parts.Add((wristL,9,Pick(17,wristL),new(2,2,6)));
		if ( wristR >= 0 ) Parts.Add((wristR,10,Pick(23,wristR),new(2,2,6)));
		return true;
	}

	void Mesh( int id, Vector3 translation )
	{
		if ( RuneScapeMount.Marker(id) ) return;
		var bytes = cache.Group( 7, id );
		bool modern = bytes[^1] == 255 && bytes[^2] == 255;
		var footer = new Buffer530( bytes, bytes.Length - (modern ? 23 : 18) );
		int vertices = footer.Short(), faces = footer.Short(), textures = footer.Byte();
		int flags = footer.Byte(), priority = footer.Byte(), alpha = footer.Byte(), skins = footer.Byte();
		int textured = modern ? footer.Byte() : 0, labels = footer.Byte();
		int dx = footer.Short(), dy = footer.Short(), dz = footer.Short();
		int indexSize = footer.Short(), mapSize = modern ? footer.Short() : 0;
		var r = new Buffer530( bytes, modern ? textures : 0 );
		var mask = r.Take( vertices );
		var modes = modern && (flags & 1) != 0 ? r.Take( faces ) : new byte[faces];
		var codes = r.Take( faces );
		if ( priority == 255 ) r.Skip( faces );
		var faceGroups = skins != 0 ? r.Take(faces) : null;
		if ( !modern && (flags & 1) != 0 ) modes = r.Take( faces );
		var bones = labels == 1 ? r.Take( vertices ) : new byte[vertices];
		var opacity = alpha != 0 ? r.Take( faces ) : new byte[faces];
		var indices = new Buffer530( r.Take( indexSize ) );
		int[] textureIds = textured != 0 ? r.Shorts( faces ) : new int[faces];
		var map = new Buffer530( r.Take( mapSize ) );
		var colors = r.Shorts( faces );
		var mapping = new (int,int,int)[textures];
		void TextureTriangles()
		{
			for ( int t = 0; t < textures; t++ )
				if ( !modern || bytes[t] == 0 ) mapping[t] = (r.Short(),r.Short(),r.Short());
		}
		if ( !modern ) TextureTriangles();
		Buffer530[] axes = [new( r.Take( dx ) ), new( r.Take( dy ) ), new( r.Take( dz ) )];
		if ( modern ) TextureTriangles();
		var projections = new TextureProjection[textures];
		int complex = modern ? bytes.Take(textures).Count(t => t != 0) : 0;
		if ( complex > 0 )
		{
			var normals = new Buffer530(r.Take(6*complex));
			var sizes = new Buffer530(r.Take(6*complex));
			var rotations = new Buffer530(r.Take(complex));
			var directions = new Buffer530(r.Take(complex));
			for ( int i = 0; i < textures; i++ )
				if ( bytes[i] != 0 ) projections[i] = new(bytes[i],normals,sizes,rotations,directions,r);
		}
		int firstFace = Faces.Count;
		var raw = new Vector3[vertices];
		var mapped = new List<(int Face,int A,int B,int C,TextureProjection Project)>();
		int offset = Positions.Count;
		double[] point = [translation.x,translation.y,translation.z];
		for ( int v = 0; v < vertices; v++ )
		{
			for ( int i = 0; i < 3; i++ )
				if ( (mask[v] & (1 << i)) != 0 ) point[i] += axes[i].Smart();
			if ( npc != null || entry?.Animation is >= 0 and < 65535 )
			{
				if ( !groups.TryGetValue( bones[v], out var group ) ) groups[bones[v]] = group = new();
				group.Add( point.ToArray() );
			}
			raw[v] = new((float)point[0],(float)point[1],(float)point[2]);
			Positions.Add( World( point ) );
			Skin.Add( npc == null && entry?.Animation is not (>= 0 and < 65535) ? (byte)0 : bones[v] );
		}
		int a = 0, b = 0, c = 0, last = 0;
		for ( int i = 0; i < faces; i++ )
		{
			switch ( codes[i] )
			{
				case 1: a = last + indices.Smart(); b = last = a + indices.Smart(); break;
				case 2: b = c; break;
				case 3: a = c; break;
				case 4: (a,b) = (b,a); break;
				default: throw new InvalidDataException( "Invalid face code" );
			}
			c = last = last + indices.Smart();
			if ( (uint)a >= vertices || (uint)b >= vertices || (uint)c >= vertices )
				throw new InvalidDataException( $"Model {id}: invalid face {i}" );
			int texture = modern ? textureIds[i]-1 : (modes[i]&2) != 0 ? colors[i] : -1;
			int uv = texture < 0 ? -1 : !modern ? modes[i]>>2 : mapSize > 0 ? map.Byte()-1 : -1;
			// RT4 GlModel drops triangleInfo 2. In the old format that bit
			// instead indicates a texture reference.
			if ( opacity[i] == 255 && (faceGroups == null || entry?.Animation is not (>=0 and <65535) && npc?.ObjectNpc!=true) || (modern && modes[i] == 2) ) continue;
			SourceModels.Add(id);
			Alpha.Add( opacity[i] );
			FaceGroups.Add(faceGroups == null ? -1 : faceGroups[i]);
			if ( (uint)uv < textures && projections[uv] is { } project )
			{
				project.Include(raw[a]);
				project.Include(raw[b]);
				project.Include(raw[c]);
				mapped.Add((Faces.Count,a,b,c,project));
			}
			Textures.Add( (npc?.Textures ?? entry?.Textures)?.GetValueOrDefault(texture,texture) ?? texture );
			var (u,v,w) = (uint)uv < textures ? mapping[uv] : (a,b,c);
			if ( u == v || u == w || v == w || (uint)u >= vertices || (uint)v >= vertices || (uint)w >= vertices )
				(u,v,w) = (a,b,c);
			if ( texture >= 0 && uv < 0 )
				Projected[Faces.Count] = [new Vector2(0,1),new Vector2(1,1),new Vector2(0,0)];
			Mapping.Add( (offset+u,offset+v,offset+w) );
			int color = (npc?.Colors ?? entry?.Colors)?.GetValueOrDefault( colors[i], colors[i] ) ?? colors[i];
			if ( !modern && texture >= 0 ) color = 127;
			Faces.Add( (a + offset, b + offset, c + offset, color) );
			Flat.Add( (modes[i] & 1) != 0 );
		}
		foreach ( var face in mapped )
			Projected[face.Face] = face.Project.Triangle(raw[face.A],raw[face.B],raw[face.C]);
		if ( Faces.Count-firstFace < 5 ) return;
		var uses = new int[vertices];
		for ( int i=firstFace; i<Faces.Count; i++ )
		{
			var f = Faces[i];
			uses[f.A-offset]++; uses[f.B-offset]++; uses[f.C-offset]++;
		}
		// Preserve animation pivots. Cull detached horizontal markers and the
		// centered, tile-sized helper plane below animated object NPCs.
		// A detached helper quad uses one diagonal twice and its two tips once.
		// Keep real floors, connected caps and textured foliage.
		var tips = new Dictionary<(int,int,int),int>();
		var hidden = new HashSet<int>();
		if ( npc == null )
		{
			FindSheets(raw,offset,firstFace,hidden);
			// A lone black, downward marker amid textured canopy faces.
			if ( Textures.Count-firstFace>4 && Textures.Skip(firstFace).Count(t=>t<0)==1 )
			{
				int i = Textures.FindIndex(firstFace,t=>t<0);
				var (a0,b0,c0,hsl) = Faces[i];
				var normal = Vector3.Cross(Positions[b0]-Positions[a0],Positions[c0]-Positions[a0]).Normal;
				if ( hsl==0 && normal.z < -0.95f && Positions[a0].z>0 ) hidden.Add(i);
			}
		}
		for ( int i=firstFace; i<Faces.Count; i++ )
		{
			var f = Faces[i];
			int ia=f.A-offset,ib=f.B-offset,ic=f.C-offset;
			if ( Textures[i]>=0 || Math.Abs(raw[ia].y)>10 || raw[ia].y!=raw[ib].y || raw[ia].y!=raw[ic].y ) continue;
			if ( uses[ib]==1 ) (ia,ib,ic)=(ib,ic,ia);
			else if ( uses[ic]==1 ) (ia,ib,ic)=(ic,ia,ib);
			if ( uses[ia]!=1 || uses[ib]!=2 || uses[ic]!=2 ) continue;
			if ( tips.TryGetValue((ic,ib,f.Color),out int other) )
			{
				var g=Faces[other];
				int d=g.A+g.B+g.C-3*offset-ib-ic;
				var sum=raw[ia]+raw[ib]+raw[ic]+raw[d];
				if ( Math.Abs(sum.x)>12 || Math.Abs(sum.z)>12 ) continue;
				hidden.Add(i);
				hidden.Add(other);
			}
			else tips[(ib,ic,f.Color)]=i;
		}
		bool Corner(Vector3 p) => p.y==0 && Math.Abs(p.x)==Math.Abs(p.z) && Math.Abs(p.x) is >=62 and <=64;
		for ( int i=Faces.Count-1; i>=firstFace; i-- )
		{
			var f = Faces[i];
			int ia=f.A-offset, ib=f.B-offset, ic=f.C-offset;
			var pa=raw[ia]; var pb=raw[ib]; var pc=raw[ic];
			if ( !hidden.Contains(i) && (pa.y!=pb.y || pa.y!=pc.y) ) continue;
			bool pivot = bones[ia]==bones[ib] && bones[ia]==bones[ic] && Math.Abs(pa.y)<=10 &&
				((bones[ia]==0 && f.Color==61) || (bones[ia]==255 && f.Color is 29113 or 4626));
			bool marker = uses[ia]==1 && uses[ib]==1 && uses[ic]==1 &&
				Math.Max(pa.Distance(pb),Math.Max(pb.Distance(pc),pc.Distance(pa)))<=24 &&
				Math.Abs(pa.x+pb.x+pc.x)<=8 && Math.Abs(pa.z+pb.z+pc.z)<=8;
			if ( !hidden.Contains(i) && (npc == null || !pivot && !marker && !(Textures[i]<0 && npc.ObjectNpc && Corner(pa) && Corner(pb) && Corner(pc))) ) continue;
			Faces.RemoveAt(i); Flat.RemoveAt(i); Alpha.RemoveAt(i); FaceGroups.RemoveAt(i); Mapping.RemoveAt(i);
			SourceModels.RemoveAt(i); Textures.RemoveAt(i);
			for ( int j=i; j<Faces.Count; j++ )
				if ( Projected.Remove(j+1,out var uv) ) Projected[j]=uv;
				else Projected.Remove(j);
			Projected.Remove(Faces.Count);
		}
	}

	public (int[] Durations, Transform[][] Poses) Sequence( int id, bool death )
	{
		var r = cache.File( 20, id >> 7, id & 127 );
		for ( int op = r.Byte(); op != 1; op = r.Byte() )
		{
			if ( op == 3 ) r.Skip(r.Byte());
			else if ( op is 2 or 6 or 7 ) r.Skip( 2 );
			else if ( op is 5 or 8 or 9 or 10 or 11 ) r.Skip( 1 );
			else if ( op is not (4 or 14 or 15 or 16) ) throw new InvalidDataException( $"Sequence opcode {op}" );
		}
		int count = r.Short();
		var ticks = r.Shorts( count );
		var ids = r.Shorts( count );
		// Death clips can contain multi-second holds (even before the
		// last key). Don't spread those waits over the fall during interpolation.
		if ( death )
		{
			int hold = Array.FindIndex( ticks, t => t >= 50 );
			if ( hold > 0 ) ticks = ticks[..hold];
			else if ( hold == 0 ) ticks[0] = 1;
		}
		var poses = new Transform[ticks.Length][];
		var opacity = new Dictionary<int,int[]>();
		for ( int i = 0; i < ticks.Length; i++ )
			poses[i] = Pose(cache.File(0,r.Short(),ids[i]),opacity,i,ticks.Length);
		if ( opacity.Count>0 && (entry != null || npc?.ObjectNpc==true) && Clips[0].Id==id ) BuildOpacity(id,opacity,ticks);
		return (ticks, poses);
	}

	(int Kind, byte[] Labels)[] Skeleton( int id )
	{
		if ( bases.TryGetValue( id, out var existing ) ) return existing;
		var r = new Buffer530( cache.Group( 1, id ) );
		int n = r.Byte();
		var kinds = r.Take( n );
		r.Skip( 3 * n );
		var lengths = r.Take( n );
		return bases[id] = kinds.Select( (kind, i) => ((int)kind, r.Take( lengths[i] )) ).ToArray();
	}

	Transform[] Pose(Buffer530 frame,Dictionary<int,int[]> opacity,int key,int countKeys)
	{
		// Track the pivot and forward/up endpoints alongside each group's vertices.
		var clouds = new Dictionary<int, double[][]>();
		foreach ( var part in Parts )
		{
			var p = Mean( groups[part.Pivot] );
			clouds[part.Label] = [.. groups[part.Label].Select( v => v.ToArray() ),
				p, [p[0],p[1],p[2]-1], [p[0],p[1]-1,p[2]]];
		}
		var pivot = new double[3];
		void SetPivot( byte[] labels, int[] shift )
		{
			Array.Clear( pivot );
			int count = 0;
			foreach ( var label in labels )
			{
				if ( !clouds.TryGetValue( label, out var points ) ) continue;
				count += points.Length - 3;
				for ( int j = 0; j < points.Length - 3; j++ )
					for ( int k = 0; k < 3; k++ ) pivot[k] += points[j][k];
			}
			for ( int k = 0; k < 3; k++ ) pivot[k] = (int)(pivot[k] / Math.Max( count, 1 )) + shift[k];
		}

		var ops = Skeleton( frame.Short() );
		var masks = frame.Take( frame.Byte() );
		byte[] pending = null;
		for ( int i = 0; i < masks.Length; i++ )
		{
			var (kind, labels) = ops[i];
			if ( kind == 0 ) pending = labels;
			if ( masks[i] == 0 ) continue;
			if ( kind is 1 or 2 or 3 && pending != null )
			{
				SetPivot( pending, [0,0,0] );
				pending = null;
			}
			var values = new int[3];
			for ( int k = 0; k < 3; k++ )
			{
				int v = (masks[i] & (1 << k)) != 0 ? frame.Smart() : kind == 3 ? 128 : 0;
				values[k] = kind == 2 ? (v & 255) * 8 + (v >> 8 & 7) : v;
			}
			if ( kind == 0 )
			{
				SetPivot( labels, values );
				pending = null;
				continue;
			}
			if ( kind == 5 )
			{
				foreach ( int label in labels )
				{
					if ( !opacity.TryGetValue(label,out var track) ) opacity[label] = track = new int[countKeys];
					track[key] += values[0]*8;
				}
				continue;
			}
			if ( kind is not (1 or 2 or 3) && unsupported.Add(kind) )
				Log.Warning($"Unsupported animation transform {kind} in {entry?.Title ?? npc?.Title}");
			foreach ( int label in labels )
			{
				if ( !clouds.TryGetValue( label, out var points ) ) continue;
				if ( kind == 2 )
				{
					Rotate( points, pivot, 0, 1, -values[2] );
					Rotate( points, pivot, 1, 2, values[0] );
					Rotate( points, pivot, 2, 0, values[1] );
				}
				else if ( kind is 1 or 3 )
				{
					foreach ( var point in points )
						for ( int k = 0; k < 3; k++ )
							point[k] = kind == 1 ? point[k] + values[k] : pivot[k] + (point[k] - pivot[k]) * values[k] / 128;
				}
			}
		}

		var world = new Transform[Parts.Count];
		var local = new Transform[Parts.Count];
		for ( int i = 0; i < Parts.Count; i++ )
		{
			var part = Parts[i];
			var cloud = clouds[part.Label];
			var origin = World( cloud[^3] );
			var forward = (World( cloud[^2] ) - origin).Normal;
			var up = (World( cloud[^1] ) - origin).Normal;
			float scale = (World(cloud[^2])-origin).Length / Math.Max(0.0001f,World(new double[]{0,0,-1}).Length);
			var rotation = forward.IsNearlyZero() || up.IsNearlyZero() ? Rotation.Identity : Rotation.LookAt(forward,up);
			world[i] = new Transform(origin,rotation,Math.Max(0.001f,scale));
			local[i] = part.Parent < 0 ? world[i] : world[part.Parent].ToLocal( world[i] );
		}
		return local;
	}

	static void Rotate( double[][] points, double[] pivot, int a, int b, int angle )
	{
		double t = angle * Math.Tau / 2048, c = Math.Cos( t ), s = Math.Sin( t );
		foreach ( var point in points )
		{
			double x = point[a] - pivot[a], y = point[b] - pivot[b];
			point[a] = pivot[a] + x * c - y * s;
			point[b] = pivot[b] + x * s + y * c;
		}
	}
}
