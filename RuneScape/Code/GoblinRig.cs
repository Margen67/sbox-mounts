namespace RuneScape;

// Decode the revision 530 skin groups into a rigid skeleton. All transforms
// are applied in cache coordinates before converting to s&box world axes.
internal sealed class GoblinRig( Cache530 cache )
{
	public readonly List<Vector3> Positions = new();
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
	public int Bodies { get; private set; }
	public (string Name, int Id)[] Clips { get; private set; }
	readonly Dictionary<int, List<double[]>> groups = new();
	readonly Dictionary<int, (int Kind, byte[] Labels)[]> bases = new();

	static Vector3 World( double[] p )
	{
		const double scale = 0.34 * 125 / 128;
		return new Vector3( (float)(-p[2] * scale), (float)(p[0] * scale), (float)(-p[1] * scale) ) * LumbridgeGoblin.Size;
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

	public void Read()
	{
		const int npc = 1769;
		var r = cache.File( 18, npc >> 7, npc & 127 );
		int bas = -1;
		for ( int op = r.Byte(); op != 0; op = r.Byte() )
		{
			switch ( op )
			{
				case 1:
					foreach ( int id in r.Shorts( r.Byte() ) ) Mesh( id );
					break;
				case 2: case >= 30 and <= 34:
					while ( r.Byte() != 0 ) { }
					break;
				case 12: case 100: case 101: case 119: r.Skip( 1 ); break;
				case 40: case 41: r.Skip( 4 * r.Byte() ); break;
				case 60: r.Skip( 2 * r.Byte() ); break;
				case 95: case 97: case 98: r.Skip( 2 ); break;
				case 127: bas = r.Short(); break;
				default: throw new InvalidDataException( $"Unexpected NPC opcode {op}" );
			}
		}
		var set = cache.File( 2, 32, bas );
		if ( set.Byte() != 1 ) throw new InvalidDataException( "Missing base animations" );
		Clips = [("idle",set.Short()), ("walk",set.Short()), ("attack",6185), ("hurt",6183), ("death",6182)];

		Bodies = Parts.Count;
		foreach ( int label in groups.Keys.OrderBy( x => x ) )
		{
			if ( Parts.Any( part => part.Label == label ) ) continue;
			var center = Center( label );
			int parent = Enumerable.Range( 0, Bodies ).OrderBy( i => Center( Parts[i].Label ).Distance( center ) ).First();
			Parts.Add( (label, parent, label, Vector3.Zero) );
		}
		var indices = Parts.Select( (p, i) => (p.Label, Index: (byte)i) ).ToDictionary( p => p.Label, p => p.Index );
		for ( int i = 0; i < Skin.Count; i++ ) Skin[i] = indices[Skin[i]];
	}

	void Mesh( int id )
	{
		var bytes = cache.Group( 7, id );
		var footer = new Buffer530( bytes, bytes.Length - 23 );
		int vertices = footer.Short(), faces = footer.Short(), textures = footer.Byte();
		int flags = footer.Byte(), priority = footer.Byte(), alpha = footer.Byte(), skins = footer.Byte();
		int textured = footer.Byte(), labels = footer.Byte();
		if ( labels != 1 ) throw new InvalidDataException( "Missing skin groups" );
		int dx = footer.Short(), dy = footer.Short(), dz = footer.Short();
		int indexSize = footer.Short(), mapSize = footer.Short();
		var r = new Buffer530( bytes, textures );
		var mask = r.Take( vertices );
		if ( (flags & 1) != 0 ) r.Skip( faces );
		var codes = r.Take( faces );
		if ( priority == 255 ) r.Skip( faces );
		if ( skins != 0 ) r.Skip( faces );
		var bones = r.Take( vertices );
		var opacity = alpha != 0 ? r.Take( faces ) : new byte[faces];
		var indices = new Buffer530( r.Take( indexSize ) );
		if ( textured != 0 ) r.Skip( 2 * faces + mapSize );
		var colors = r.Shorts( faces );
		Buffer530[] axes = [new( r.Take( dx ) ), new( r.Take( dy ) ), new( r.Take( dz ) )];
		int offset = Positions.Count;
		var point = new double[3];
		for ( int v = 0; v < vertices; v++ )
		{
			for ( int i = 0; i < 3; i++ )
				if ( (mask[v] & (1 << i)) != 0 ) point[i] += axes[i].Smart();
			if ( !groups.TryGetValue( bones[v], out var group ) ) groups[bones[v]] = group = new();
			group.Add( point.ToArray() );
			Positions.Add( World( point ) );
			Skin.Add( bones[v] );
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
			if ( opacity[i] < 255 ) Faces.Add( (a + offset, b + offset, c + offset, colors[i]) );
		}
	}

	public (int[] Durations, Transform[][] Poses) Sequence( int id, bool death )
	{
		var r = cache.File( 20, id >> 7, id & 127 );
		for ( int op = r.Byte(); op != 1; op = r.Byte() )
		{
			if ( op is 5 or 8 or 9 or 10 or 11 ) r.Skip( 1 );
			else if ( op is not (4 or 14 or 15 or 16) ) throw new InvalidDataException( $"Sequence opcode {op}" );
		}
		int count = r.Short();
		var ticks = r.Shorts( count );
		var ids = r.Shorts( count );
		if ( death )
		{
			if ( ticks[^1] != 300 ) throw new InvalidDataException( "Unexpected despawn frame" );
			ticks = ticks[..^1];
		}
		var poses = new Transform[ticks.Length][];
		for ( int i = 0; i < ticks.Length; i++ ) poses[i] = Pose( cache.File( 0, r.Short(), ids[i] ) );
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

	Transform[] Pose( Buffer530 frame )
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
			world[i] = new Transform( origin, Rotation.LookAt( forward, up ) );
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
