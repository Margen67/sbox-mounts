namespace RuneScape;

internal sealed partial class HdBatch
{
	readonly Dictionary<int,List<(int Material,int Start)>> repair = new();

	// Count geometric edges across material and UV boundaries.
	void CloseEdges(int id,List<(int Material,int Start)> faces)
	{
		var edges = new Dictionary<(Vector3,Vector3),(int Material,HdVertex A,HdVertex B,SurfaceRules.Rule Rule)>();
		float bottom = float.MaxValue, top = float.MinValue;
		foreach ( var (material,start) in faces )
		{
			var list = buffers[material];
			for ( int k=0; k<3; k++ )
			{
				var a = list[start+k];
				var b = list[start+(k+1)%3];
				bottom = Math.Min(bottom,a.Position.z);
				top = Math.Max(top,a.Position.z);
				if ( !edges.Remove((b.Position,a.Position)) ) edges[(a.Position,b.Position)] = (material,a,b,faceSurfaces.GetValueOrDefault((material,start)));
			}
		}
		void Add(SurfaceRules.Rule rule,int material,HdVertex a,HdVertex b,HdVertex c)
		{
			var normal = Vector3.Cross(b.Position-a.Position,c.Position-a.Position).Normal;
			if ( normal.IsNearlyZero() ) return;
			a.Normal = b.Normal = c.Normal = normal;
			var list = Buffer(material);
			faceSurfaces[(material,list.Count)] = rule;
			list.AddRange([a,b,c]);
		}
		var patch = SurfaceRules.PatchFor(id);
		float unit = WorldTerrain.Unit;
		var links = edges.Values.ToLookup(e => e.A.Position);
		var visited = new HashSet<(Vector3,Vector3)>();
		foreach ( var (material,a,b,rule) in edges.Values )
		{
			if ( Math.Abs(a.Position.z-bottom)<unit && Math.Abs(b.Position.z-bottom)<unit )
			{
				float drop = patch.BaseHeight*unit;
				if ( drop > 0 )
				{
					var c = a; var d = b;
					c.Position.z -= drop; d.Position.z -= drop;
					Add(rule,material,b,a,c); Add(rule,material,b,c,d);
				}
			}
			if ( !patch.Boundaries && patch.UndersideWidth<=0 || visited.Contains((a.Position,b.Position)) ) continue;
			// Separate openings may touch at a point. Follow edges, preferring
			// a direct closure over branching into an adjacent opening.
			var ring = new List<HdVertex> { a };
			var current = b.Position;
			// Start a three-edge loop even if its second vertex is shared.
			foreach ( var next in links[current] )
			{
				var end = next.B.Position;
				if ( !edges.ContainsKey((end,a.Position)) || visited.Contains((current,end)) || visited.Contains((end,a.Position)) ) continue;
				ring.Add(next.A);
				current = end;
				break;
			}
			while ( current != a.Position && ring.Count < 128 )
			{
				if ( !edges.TryGetValue((current,a.Position),out var edge) )
				{
					var choices = links[current].Where(e => !visited.Contains((current,e.B.Position))).Take(2).ToArray();
					if ( choices.Length!=1 ) break;
					edge = choices[0];
				}
				if ( visited.Contains((current,edge.B.Position)) || ring.Any(v => v.Position==current) ) break;
				ring.Add(edge.A);
				current = edge.B.Position;
			}
			if ( ring.Count<3 || current != a.Position ) continue;
			for ( int i=0; i<ring.Count; i++ )
				visited.Add((ring[i].Position,ring[(i+1)%ring.Count].Position));
			var normal = Vector3.Zero;
			for ( int i=2; i<ring.Count; i++ )
				normal += Vector3.Cross(ring[i-1].Position-a.Position,ring[i].Position-a.Position);
			float area = normal.Length/(2*unit*unit);
			normal = normal.Normal;
			if ( normal.IsNearlyZero() || ring.Any(v => Math.Abs(Vector3.Dot(normal,v.Position-a.Position))>unit) ) continue;
			float height = ring.Average(v => v.Position.z);
			var size = BBox.FromPoints(ring.Select(v=>v.Position).ToArray()).Size;
			bool include = patch.Matches((height-bottom)/unit,(top-bottom)/unit,Math.Abs(normal.z),area,Math.Max(size.x,size.y)/unit);
			if ( !include && !(height <= bottom+unit && patch.UndersideWidth>0 &&
				Math.Min(size.x,size.y) <= patch.UndersideWidth*unit) ) continue;
			// Only use a fan where the boundary is convex.
			bool convex = true;
			for ( int i=0; i<ring.Count; i++ )
			{
				var p = ring[(i+1)%ring.Count].Position;
				if ( Vector3.Dot(normal,Vector3.Cross(p-ring[i].Position,ring[(i+2)%ring.Count].Position-p)) < -0.001f ) convex = false;
			}
			if ( convex )
				for ( int i=2; i<ring.Count; i++ ) Add(rule,material,ring[i],ring[i-1],a);
		}
	}
}
