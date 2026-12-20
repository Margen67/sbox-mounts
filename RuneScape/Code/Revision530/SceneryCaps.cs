namespace RuneScape;

internal sealed partial class HdBatch
{
	readonly Dictionary<int,List<(int Material,int Start)>> repair = new();

	// Count geometric edges across material and UV boundaries.
	void CloseEdges(int id,List<(int Material,int Start)> faces)
	{
		var edges = new Dictionary<(Vector3,Vector3),(int Material,HdVertex A,HdVertex B)>();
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
				if ( !edges.Remove((b.Position,a.Position)) ) edges[(a.Position,b.Position)] = (material,a,b);
			}
		}
		void Add(int material,HdVertex a,HdVertex b,HdVertex c)
		{
			var normal = Vector3.Cross(b.Position-a.Position,c.Position-a.Position).Normal;
			if ( normal.IsNearlyZero() ) return;
			a.Normal = b.Normal = c.Normal = normal;
			var list = Buffer(material);
			faceSurfaces[(material,list.Count)] = SurfaceRules.Collides(id,material >= HdMaterial.BlendBase ? material-HdMaterial.BlendBase-1 : material) ? SurfaceRules.Model(id) : byte.MaxValue;
			list.AddRange([a,b,c]);
		}
		var mode = SurfaceRules.Caps(id);
		float unit = WorldTerrain.Unit;
		var links = edges.Values.GroupBy(e => e.A.Position).Where(g => g.Count()==1).ToDictionary(g => g.Key,g => g.First());
		var visited = new HashSet<Vector3>();
		foreach ( var (material,a,b) in edges.Values )
		{
			if ( Math.Abs(a.Position.z-bottom)<unit && Math.Abs(b.Position.z-bottom)<unit )
			{
				float drop = SurfaceRules.BaseHeight(id)*unit;
				if ( drop > 0 )
				{
					var c = a; var d = b;
					c.Position.z -= drop; d.Position.z -= drop;
					Add(material,b,a,c); Add(material,b,c,d);
				}
			}
			if ( mode == null || visited.Contains(a.Position) ) continue;
			var ring = new List<HdVertex>();
			var current = a.Position;
			while ( links.TryGetValue(current,out var edge) && visited.Add(current) && ring.Count < 128 )
			{
				ring.Add(edge.A);
				current = edge.B.Position;
			}
			if ( ring.Count<3 || current != a.Position ) continue;
			var normal = Vector3.Zero;
			for ( int i=2; i<ring.Count; i++ )
				normal += Vector3.Cross(ring[i-1].Position-a.Position,ring[i].Position-a.Position);
			normal = normal.Normal;
			if ( normal.IsNearlyZero() || ring.Any(v => Math.Abs(Vector3.Dot(normal,v.Position-a.Position))>unit) ) continue;
			float height = ring.Average(v => v.Position.z);
			bool include = mode switch
			{
				"bottom" or "closedBottom" => height <= bottom+unit,
				"aboveBase" => height > bottom+unit,
				"nonvertical" => Math.Abs(normal.z)>0.1f,
				"nonverticalAboveBase" => Math.Abs(normal.z)>0.1f && height > bottom+unit,
				"upper" => height >= (bottom+top)*0.5f,
				"raised" or "raisedTwo" => height > bottom+3.5f*unit,
				"thinSheet" => top-bottom < 4*unit,
				_ => true
			};
			var size = BBox.FromPoints(ring.Select(v=>v.Position).ToArray()).Size;
			if ( !include && !(height <= bottom+unit && SurfaceRules.Underside(id)>0 &&
				Math.Min(size.x,size.y) <= SurfaceRules.Underside(id)*unit) ) continue;
			// Only use a fan where the boundary is convex.
			bool convex = true;
			for ( int i=0; i<ring.Count; i++ )
			{
				var p = ring[(i+1)%ring.Count].Position;
				if ( Vector3.Dot(normal,Vector3.Cross(p-ring[i].Position,ring[(i+2)%ring.Count].Position-p)) < -0.001f ) convex = false;
			}
			if ( convex )
				for ( int i=2; i<ring.Count; i++ ) Add(material,ring[i],ring[i-1],a);
		}
	}
}
