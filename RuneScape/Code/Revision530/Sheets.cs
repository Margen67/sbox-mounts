namespace RuneScape;

internal sealed partial class CacheRig
{
	// Test native geometry before adding back faces. Match edges by position
	// across UV seams, so a real underside or a closed canopy has no open rim.
	void FindSheets(Vector3[] points,int offset,int first,HashSet<int> removed)
	{
		(Vector3 A,Vector3 B,Vector3 C) Triangle(int i)
		{
			var (a,b,c,_) = Faces[i];
			return (points[a-offset],points[b-offset],points[c-offset]);
		}
		var planes = new Dictionary<int,Vector3>();
		for ( int i=first; i<Faces.Count; i++ )
		{
			var (a,b,c) = Triangle(i);
			var n = Vector3.Cross(b-a,c-a);
			if ( n.y>0 && (n.x*n.x+n.z*n.z)*49<n.y*n.y ) planes[i] = n/n.y;
		}
		if ( planes.Count<2 ) return;

		static (Vector3,Vector3) Edge(Vector3 a,Vector3 b)
			=> (a.x,a.y,a.z).CompareTo((b.x,b.y,b.z))<0 ? (a,b) : (b,a);
		IEnumerable<(Vector3,Vector3)> Edges(int i)
		{
			var (a,b,c) = Triangle(i);
			yield return Edge(a,b);
			yield return Edge(b,c);
			yield return Edge(c,a);
		}
		IEnumerable<Vector3> Corners(int i)
		{
			var (a,b,c) = Triangle(i);
			yield return a;
			yield return b;
			yield return c;
		}
		var links = new Dictionary<(Vector3,Vector3),List<int>>();
		for ( int i=first; i<Faces.Count; i++ )
		foreach ( var edge in Edges(i) )
		{
			if ( !links.TryGetValue(edge,out var faces) ) links[edge] = faces = new();
			faces.Add(i);
		}
		var visited = new HashSet<int>();
		foreach ( var (seed,normal) in planes )
		{
			if ( !visited.Add(seed) ) continue;
			var origin = Triangle(seed).A;
			float Gap(Vector3 p) => Vector3.Dot(normal,p-origin);
			var patch = new HashSet<int>{seed};
			var stack = new Stack<int>();
			stack.Push(seed);
			while ( stack.TryPop(out int i) )
			foreach ( var edge in Edges(i) )
			foreach ( int other in links[edge] )
			{
				if ( visited.Contains(other) || !planes.ContainsKey(other) || Corners(other).Any(p=>Math.Abs(Gap(p))>2.5f) ) continue;
				visited.Add(other);
				patch.Add(other);
				stack.Push(other);
			}
			if ( patch.Count<2 ) continue;
			var bounds = BBox.FromPoints(patch.SelectMany(Corners).ToArray());
			if ( bounds.Size.x<32 || bounds.Size.z<32 ) continue;
			int open=0, attached=0, branches=0;
			foreach ( var edge in patch.SelectMany(Edges).Distinct() )
			{
				var neighbors = links[edge];
				if ( neighbors.Count==1 ) { open++; continue; }
				var external = neighbors.Where(f=>!patch.Contains(f)).SelectMany(Corners).Select(Gap).ToArray();
				if ( external.Length==0 ) continue;
				attached++;
				if ( external.Max()>4 && external.Min() < -4 ) branches++;
			}
			// A flat underside spanning whole tiles below the base is a projection plane.
			if ( open>=3 && bounds.Size.y<0.01f && bounds.Mins.y>0 &&
				bounds.Size.x>=128 && bounds.Size.z>=128 && bounds.Size.x%128==0 && bounds.Size.z%128==0 &&
				patch.Count<Faces.Count-first && points.Any(p=>p.y<0) )
			{
				removed.UnionWith(patch);
				continue;
			}
			if ( open<3 || attached>2 ) continue;
			if ( attached>0 && branches==attached ) { removed.UnionWith(patch); continue; }
			var body = Enumerable.Range(first,Faces.Count-first).Where(i=>!patch.Contains(i)).SelectMany(Corners).ToArray();
			if ( body.Length==0 ) continue;
			var rest = BBox.FromPoints(body);
			float bottom = Math.Max(rest.Maxs.y,bounds.Maxs.y);
			bool cutsBase = bounds.Mins.y>=bottom-2 && rest.Mins.y<=bottom-16 &&
				body.Any(p=>p.y>=bottom-2 && p.x>bounds.Mins.x && p.x<bounds.Maxs.x && p.z>bounds.Mins.z && p.z<bounds.Maxs.z);
			static bool Extends(float low,float high,float a,float b) => Math.Max(a-low,high-b)>=Math.Max(16,(high-low)/4);
			if ( attached==0 && cutsBase || attached==1 &&
				(Extends(bounds.Mins.x,bounds.Maxs.x,rest.Mins.x,rest.Maxs.x) ||
				 Extends(bounds.Mins.z,bounds.Maxs.z,rest.Mins.z,rest.Maxs.z)) ) removed.UnionWith(patch);
		}
	}
}
