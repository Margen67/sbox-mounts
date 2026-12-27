namespace RuneScape;

internal sealed partial class CacheRig
{
	// The cache resets a symmetric rotor after a fraction of a turn. Interpolating
	// that reset sends every blade backwards. Fit the axle from the moving keys.
	internal static (int[],Transform[][]) FullTurn(int[] ticks, Transform[][] poses)
	{
		int count = poses.Length;
		var tracks = new List<(int Bone,Vector3 Axis,Vector3 Pivot)>();
		int steps = 0;
		for ( int bone=1; bone<poses[0].Length; bone++ )
		{
			var deltas = new List<Vector3>();
			for ( int i=0; i<count; i++ )
			{
				var q = poses[(i+1)%count][bone].Rotation*poses[i][bone].Rotation.Inverse;
				var v = new Vector3(q.x,q.y,q.z);
				if ( v.Length<0.0001f ) continue;
				deltas.Add(v.Normal*(q.w<0 ? -1 : 1)*q.Distance(Rotation.Identity));
			}
			if ( deltas.Count<3 ) continue;
			var median = deltas.OrderBy(d=>d.Length).ElementAt(deltas.Count/2);
			var axis = median.Normal;
			var valid = deltas.Where(d=>Vector3.Dot(d.Normal,axis)>0.999f && d.Length<median.Length*2).ToArray();
			if ( valid.Length<count-1 ) continue;
			int periods = (int)Math.Round(360f/(valid.Average(d=>d.Length)*count));
			if ( periods<1 || periods>32 ) continue;
			steps = periods*count;

			var first = poses[0][bone];
			var far = poses.MaxBy(p=>p[bone].Rotation.Distance(first.Rotation))[bone];
			var turn = far.Rotation*first.Rotation.Inverse;
			var chord = far.Position-first.Position;
			var sin = Vector3.Dot(new Vector3(turn.x,turn.y,turn.z),axis);
			if ( Math.Abs(sin)<0.001f ) continue;
			var pivot = (first.Position+far.Position)*0.5f+Vector3.Cross(axis,chord)*(turn.w/(2*sin));
			tracks.Add((bone,axis,pivot));
		}
		if ( tracks.Count==0 ) return (ticks,poses);
		var frames = new Transform[steps][];
		var durations = new int[steps];
		for ( int i=0; i<steps; i++ )
		{
			frames[i] = poses[i%count].ToArray();
			durations[i] = ticks[i%count];
			foreach ( var (bone,axis,pivot) in tracks )
			{
				var spin = Rotation.FromAxis(axis,360f*i/steps);
				var start = poses[0][bone];
				frames[i][bone] = new Transform(pivot+spin*(start.Position-pivot),spin*start.Rotation,start.Scale);
			}
		}
		return (durations,frames);
	}
}
