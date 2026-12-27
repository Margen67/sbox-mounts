namespace RuneScape;

internal sealed partial class HdBatch
{
	readonly Dictionary<int,List<(int Material,int Start)>> repair = new();

	// A patch must have a clear sightline to the exterior on its front side.
	// Check the completed mesh before compacting any material buffer so results
	// don't depend on material order. Original and explicit reverse faces stay.
	void CullHiddenPatches(Dictionary<int,int> starts)
	{
		var hidden = new List<(int Material,int Start)>();
		bool Clear(Vector3 point,Vector3 direction)
		{
			foreach ( var list in buffers.Values )
			for ( int j=0; j<list.Count; j+=3 )
			{
				var a=list[j].Position;
				var ab=list[j+1].Position-a;
				var ac=list[j+2].Position-a;
				var p=Vector3.Cross(direction,ac);
				float det=Vector3.Dot(ab,p);
				// Trace back from the potential viewer. Only front faces occlude.
				if ( det>=-0.00001f ) continue;
				var offset=point-a;
				float u=Vector3.Dot(offset,p);
				if ( u>0 || u<det ) continue;
				var q=Vector3.Cross(offset,ab);
				float v=Vector3.Dot(direction,q);
				if ( v>0 || u+v<det ) continue;
				if ( Vector3.Dot(ac,q)<det*0.001f ) return false;
			}
			return true;
		}

		bool Visible(Vector3 a,Vector3 b,Vector3 c)
		{
			var normal=Vector3.Cross(b-a,c-a).Normal;
			var center=(a+b+c)/3;
			if ( Clear(center,normal) ) return true;
			var u=(b-a).Normal;
			var v=Vector3.Cross(normal,u);
			foreach ( var point in new[]{center,center*0.1f+a*0.9f,center*0.1f+b*0.9f,center*0.1f+c*0.9f} )
			{
				if ( point!=center && Clear(point,normal) ) return true;
				for ( int x=-1; x<=1; x++ )
				for ( int y=-1; y<=1; y++ )
				{
					if ( x==0 && y==0 ) continue;
					var radial=u*x+v*y;
					if ( Clear(point,normal+radial) || Clear(point,normal+radial*5) ) return true;
				}
			}
			return false;
		}

		foreach ( var (material,list) in buffers )
		for ( int i=list.Count-3; i>=starts.GetValueOrDefault(material); i-=3 )
			if ( !Visible(list[i].Position,list[i+1].Position,list[i+2].Position) )
				hidden.Add((material,i));

		// Remove in descending order, keeping the collision rule with its triangle.
		foreach ( var (material,i) in hidden )
		{
			var list=buffers[material];
			int last=list.Count-3;
			if ( i!=last )
			{
				for ( int k=0; k<3; k++ ) list[i+k]=list[last+k];
				faceSurfaces[(material,i)]=faceSurfaces.GetValueOrDefault((material,last));
			}
			faceSurfaces.Remove((material,last));
			list.RemoveRange(last,3);
		}
	}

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
		var openings = new List<(List<HdVertex> Ring,Vector3 Normal)>();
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
					if ( choices.Length==0 ) break;
					edge = choices[0];
					if ( choices.Length>1 )
					{
						// Follow the nearest closing path when loops share corners.
						var queue = new Queue<Vector3>();
						var seen = new HashSet<Vector3> { current };
						queue.Enqueue(a.Position);
						while ( queue.Count>0 )
						{
							var goal = queue.Dequeue();
							var next = links[current].FirstOrDefault(e=>e.B.Position==goal && !visited.Contains((current,goal)));
							if ( next.A.Position==current && next.B.Position==goal ) { edge=next; break; }
							foreach ( var e in edges.Keys )
								if ( e.Item2==goal && !visited.Contains(e) && seen.Add(e.Item1) ) queue.Enqueue(e.Item1);
						}
					}
				}
				if ( visited.Contains((current,edge.B.Position)) || ring.Any(v => v.Position==current) ) break;
				ring.Add(edge.A);
				current = edge.B.Position;
			}
			if ( ring.Count<3 || current != a.Position ) continue;
			for ( int i=0; i<ring.Count; i++ )
				visited.Add((ring[i].Position,ring[(i+1)%ring.Count].Position));
			// A rail may have a single rim continuing up both ends. Extract just
			// its lower run rather than spanning the whole height of the wall.
			float low=ring.Min(v=>v.Position.z);
			if ( patch.UndersideWidth>0 && ring.Any(v=>v.Position.z>low+unit) )
			{
				var lower=ring.Where(v=>v.Position.z<=low+0.01f).ToList();
				if ( lower.Count>=3 )
				{
					var span=BBox.FromPoints(lower.Select(q=>q.Position).ToArray()).Size;
					if ( Math.Min(span.x,span.y)<=patch.UndersideWidth*unit && Area(lower).z>0 )
					{
						openings.Add((lower,Vector3.Up));
						// Railing bases meet the recessed bevel of the support.
						// Continue just the outer bottom edge to the join.
						if ( patch.UndersideExtension>0 )
						for ( int j=0; j<lower.Count; j++ )
						{
							var x=lower[j]; var y=lower[(j+1)%lower.Count];
							if ( x.Position.y!=-WorldTerrain.TileSize/2 || y.Position.y!=x.Position.y ||
								!edges.TryGetValue((x.Position,y.Position),out var e) ) continue;
							x=e.A; y=e.B;
							var end=y; var start=x;
							start.Position.y-=patch.UndersideExtension*unit;
							end.Position.y=start.Position.y;
							start.UV.y-=patch.UndersideExtension/128;
							end.UV.y-=patch.UndersideExtension/128;
							Add(e.Rule,e.Material,x,y,end);
							Add(e.Rule,e.Material,x,end,start);
						}
						continue;
					}
				}
			}
			var normal = Area(ring);
			float area = normal.Length/(2*unit*unit);
			normal = normal.Normal;
			if ( normal.IsNearlyZero() ) continue;
			var size = BBox.FromPoints(ring.Select(v=>v.Position).ToArray()).Size;
			bool planar = ring.All(v=>Math.Abs(Vector3.Dot(normal,v.Position-a.Position))<=unit);
			// Slates have stepped edges. Retain their exact vertices when the
			// rim projects to a coherent pitched opening.
			bool folded = !planar && (normal.z<0.48f || size.z>Math.Max(size.x,size.y)*1.1f);
			if ( folded )
			{
				// Paired rails of a vertical extrusion form the bottom and top
				// independently. Never span its open ends with a diagonal fan.
				foreach ( bool upper in new[]{false,true} )
				{
					float z=upper ? ring.Max(v=>v.Position.z) : ring.Min(v=>v.Position.z);
					var section=ring.Where(v=>Math.Abs(v.Position.z-z)<0.01f).ToList();
					if ( section.Count<3 || !section.Select((v,i)=>edges.ContainsKey((v.Position,section[(i+1)%section.Count].Position))).Any(x=>x) ) continue;
					float signed=Area(section).z;
					if ( signed*(upper ? -1 : 1)<=0 ) continue;
					var bounds=BBox.FromPoints(section.Select(v=>v.Position).ToArray()).Size;
					if ( !patch.Matches((z-bottom)/unit,(top-bottom)/unit,1,Math.Abs(signed)/(2*unit*unit),Math.Max(bounds.x,bounds.y)/unit) ) continue;
					openings.Add((section,upper ? Vector3.Down : Vector3.Up));
				}
				continue;
			}
			float height = ring.Average(v => v.Position.z);
			if ( !patch.Matches((height-bottom)/unit,(top-bottom)/unit,Math.Abs(normal.z),area,Math.Max(size.x,size.y)/unit)
				&& !(height<=bottom+unit && patch.UndersideWidth>0 && Math.Min(size.x,size.y)<=patch.UndersideWidth*unit) ) continue;
			openings.Add((ring,normal));
		}

		// Assemble opposing runs even when they belong to separate loops.
		// Limit the search to the strip inside the longest edge.
		if ( patch.UndersideWidth>0 && !openings.Any(o=>o.Ring.All(v=>v.Position.z==bottom) &&
			Area(o.Ring).z>unit*unit*patch.UndersideWidth*32) )
		{
			var atBase=edges.Values.Where(e=>e.A.Position.z==bottom && e.B.Position.z==bottom)
				.OrderByDescending(e=>(e.A.Position-e.B.Position).LengthSquared).ToArray();
			if ( atBase.Length>1 )
			{
				var origin=atBase[0].A;
				var line=atBase[0].B.Position-origin.Position;
				var axis=line.Normal;
				var inside=Vector3.Cross(Vector3.Up,axis);
				float Inset(HdVertex v)=>Vector3.Dot(v.Position-origin.Position,inside);
				float Along(HdVertex v)=>Vector3.Dot(v.Position-origin.Position,axis);
				var opposite=atBase.SelectMany(e=>new[]{e.A,e.B}).DistinctBy(v=>v.Position)
					.Where(v=>Inset(v)>unit && Inset(v)<=patch.UndersideWidth*unit+0.001f &&
						Along(v)>=0 && Along(v)<=line.Length).OrderByDescending(Along).ToList();
				if ( opposite.Count>=2 && Along(opposite[0])-Along(opposite[^1])>=line.Length*0.45f )
				{
					var strip=new List<HdVertex>{origin,atBase[0].B};
					strip.AddRange(opposite);
					if ( Triangulate(strip.ToList(),Vector3.Up)!=null )
					{
						openings.RemoveAll(o=>o.Ring.All(v=>v.Position.z==bottom && Inset(v)>=0 && Inset(v)<=patch.UndersideWidth*unit));
						openings.Add((strip,Vector3.Up));
					}
				}
			}
			// A corner post folds at the tile corner. Its two halves terminate
			// on perpendicular tile planes and need separate end panels.
			if ( atBase.Length==1 && openings.Count==0 )
			{
				foreach ( bool x in new[]{true,false} )
				{
					float Coord(Vector3 p)=>x ? p.x : p.y;
					var half=WorldTerrain.TileSize/2;
					var side=edges.Values.Where(e=>Coord(e.A.Position)==-half && Coord(e.B.Position)==-half).ToList();
					if ( side.Count<3 ) continue;
					var start=side.FirstOrDefault(e=>!side.Any(q=>q.B.Position==e.A.Position));
					if ( Coord(start.A.Position)!=-half ) continue;
					var panel=new List<HdVertex>{start.A};
					while ( side.Remove(start) )
					{
						panel.Add(start.B);
						start=side.FirstOrDefault(e=>e.A.Position==panel[^1].Position);
					}
					if ( side.Count==0 && panel.Count>=3 ) openings.Add((panel,Area(panel).Normal));
				}
			}
		}

		var consumed = new HashSet<List<HdVertex>>();
		foreach ( var (ring,normal) in openings.OrderByDescending(o=>Area(o.Ring).Length) )
		{
			if ( consumed.Contains(ring) ) continue;
			var boundary = ring.ToList();
			var u=Vector3.Cross(Math.Abs(normal.z)>0.9f ? Vector3.Left : Vector3.Up,normal).Normal;
			var v=Vector3.Cross(normal,u);
			Vector2 Project(HdVertex vertex) => new(Vector3.Dot(vertex.Position,u),Vector3.Dot(vertex.Position,v));
			bool Inside(Vector2 point)
			{
				bool inside=false;
				for ( int j=0; j<boundary.Count; j++ )
				{
					var a=Project(boundary[j]);
					var b=Project(boundary[(j+1)%boundary.Count]);
					if ( (a.y>point.y)!=(b.y>point.y) && point.x<(b.x-a.x)*(point.y-a.y)/(b.y-a.y)+a.x ) inside=!inside;
				}
				return inside;
			}
			// Join counter-wound interior loops along a visible bridge. Filling each
			// loop independently would put a solid sheet across the recessed panels.
			var holes = new List<List<HdVertex>>();
			foreach ( var hole in openings )
			{
				if ( consumed.Contains(hole.Ring) || Vector3.Dot(normal,hole.Normal)>-0.999f ||
					!hole.Ring.All(h=>Math.Abs(Vector3.Dot(normal,h.Position-ring[0].Position))<0.01f && Inside(Project(h))) ) continue;
				float best=float.MaxValue;
				int left=-1,right=-1;
				for ( int i=0; i<boundary.Count; i++ )
				for ( int j=0; j<hole.Ring.Count; j++ )
				{
					float distance=boundary[i].Position.Distance(hole.Ring[j].Position);
					if ( distance>=best || !Inside((Project(boundary[i])+Project(hole.Ring[j]))*0.5f) ) continue;
					best=distance; left=i; right=j;
				}
				if ( left<0 ) continue;
				var join=new List<HdVertex>();
				for ( int k=0; k<=hole.Ring.Count; k++ ) join.Add(hole.Ring[(right+k)%hole.Ring.Count]);
				join.Add(boundary[left]);
				boundary.InsertRange(left+1,join);
				holes.Add(hole.Ring);
			}
			var triangles=Profile(boundary,normal) ?? Triangulate(boundary,normal);
			if ( triangles==null && normal.z>0.5f && holes.Count==0 )
			{
				// Vertical steps can overlap in the sloped projection. Retry in
				// tile space without moving a single source vertex.
				triangles=Triangulate(ring.ToList(),Vector3.Up);
			}
			if ( triangles==null ) continue;
			foreach ( var hole in holes ) consumed.Add(hole);
			// Each triangle inherits the closest boundary edge's material and
			// contact rule. Unfold its UVs around that edge at native texel density.
			var sources = new List<(int Material,HdVertex A,HdVertex B,SurfaceRules.Rule Rule)>();
			foreach ( var loop in holes.Append(ring) )
			for ( int i=0; i<loop.Count; i++ )
				if ( edges.TryGetValue((loop[i].Position,loop[(i+1)%loop.Count].Position),out var source) )
					sources.Add(source);
			if ( sources.Count==0 ) continue;
			var charts = new Dictionary<int,(HdVertex Origin,Vector3 Axis,Vector2 Delta)>();
			foreach ( var (a,b,c) in triangles )
			{
				var center=(a.Position+b.Position+c.Position)/3;
				var nearest=sources[0];
				float distance=float.MaxValue;
				foreach ( var e in sources )
				{
					var line=e.B.Position-e.A.Position;
					float t=Math.Clamp(Vector3.Dot(center-e.A.Position,line)/Math.Max(0.00001f,line.LengthSquared),0,1);
					float d=(center-e.A.Position-line*t).LengthSquared;
					if ( d>=distance ) continue;
					distance=d;
					nearest=e;
				}
				var origin=nearest.A;
				var axis=nearest.B.Position-origin.Position;
				var tangent=axis.Normal;
				var across=Vector3.Cross(normal,tangent).Normal;
				var delta=(nearest.B.UV-origin.UV)/Math.Max(axis.Length,0.0001f);
				float scale=delta.Length*WorldTerrain.TileSize;
				if ( scale<0.5f || scale>4 ) delta=new Vector2(1/WorldTerrain.TileSize,0);
				// Share one continuous UV basis across adjacent ears of this
				// opening when they inherit the same texture.
				if ( !charts.TryGetValue(nearest.Material,out var chart) )
					charts[nearest.Material]=chart=(origin,tangent,delta);
				tangent=chart.Axis;
				var face=Vector3.Cross(b.Position-a.Position,c.Position-a.Position).Normal;
				if ( Math.Abs(Vector3.Dot(face,normal))<0.7f )
				{
					tangent=Vector3.Cross(face,normal).Normal;
					chart=(origin,tangent,delta);
				}
				across=Vector3.Cross(face,tangent).Normal;
				delta=chart.Delta;
				HdVertex Map(HdVertex vertex)
				{
					var local=vertex.Position-chart.Origin.Position;
					vertex.UV=chart.Origin.UV+delta*Vector3.Dot(local,tangent)+new Vector2(-delta.y,delta.x)*Vector3.Dot(local,across);
					// Keep the original boundary vertex color and bone. At a material
					// transition use the matching endpoint of this triangle's edge.
					if ( vertex.Position==origin.Position ) vertex.Packed=origin.Packed;
					if ( vertex.Position==nearest.B.Position ) vertex.Packed=nearest.B.Packed;
					return vertex;
				}
				Add(nearest.Rule,nearest.Material,Map(c),Map(b),Map(a));
			}
		}
	}

	// Tile-wide stepped profiles are extruded along one axis. Match opposing
	// steps before triangulating to keep diagonals out of the next shingle.
	static List<(HdVertex,HdVertex,HdVertex)> Profile(List<HdVertex> rim,Vector3 normal)
	{
		if ( normal.z<0.45f || rim.Count<8 ) return null;
		float half=WorldTerrain.TileSize*0.5f;
		foreach ( bool alongX in new[]{true,false} )
		{
			float Side(HdVertex v)=>alongX ? v.Position.x : v.Position.y;
			float Step(HdVertex v)=>alongX ? v.Position.y : -v.Position.x;
			int first=rim.FindIndex(v=>Side(v)==half && Step(v)==-half);
			if ( first<0 ) continue;
			var left=new List<HdVertex>(); var right=new List<HdVertex>();
			for ( int j=0; j<rim.Count; j++ )
			{
				var v=rim[(first+j)%rim.Count];
				if ( Side(v)==half ) left.Add(v);
				if ( Side(v)==-half ) right.Add(v);
			}
			right.Reverse();
			if ( left.Count!=right.Count || left.Count<4 ||
				left.Where((v,i)=>Math.Abs(Step(v)-Step(right[i]))>WorldTerrain.Unit ||
					Math.Abs(v.Position.z-right[i].Position.z)>WorldTerrain.Unit*2).Any() ) continue;
			// Build the lower envelope of the stepped rails. An interior lining
			// spans shingle ridges without copying their risers into the ceiling.
			var rails=new List<int>();
			for ( int i=0; i<left.Count; i++ )
			{
				float Height(int j)=>Math.Min(left[j].Position.z,right[j].Position.z);
				if ( rails.Count>0 && Step(left[i])==Step(left[rails[^1]]) )
				{
					if ( Height(i)>=Height(rails[^1]) ) continue;
					rails.RemoveAt(rails.Count-1);
				}
				while ( rails.Count>=2 )
				{
					int a=rails[^2], b=rails[^1];
					if ( (Height(b)-Height(a))*(Step(left[i])-Step(left[b])) <
						(Height(i)-Height(b))*(Step(left[b])-Step(left[a])) ) break;
					rails.RemoveAt(rails.Count-1);
				}
				rails.Add(i);
			}
			var result=new List<(HdVertex,HdVertex,HdVertex)>();
			for ( int i=1; i<rails.Count; i++ )
			{
				int a=rails[i-1], b=rails[i];
				result.Add((left[a],left[b],right[b]));
				result.Add((left[a],right[b],right[a]));
			}
			// Close the strips between the smooth lining and the original tile rim.
			var corners=new HashSet<Vector3>();
			foreach ( int i in rails )
			{
				corners.Add(left[i].Position);
				corners.Add(right[i].Position);
			}
			int start=rim.FindIndex(v=>corners.Contains(v.Position));
			var strip=new List<HdVertex>{rim[start]};
			for ( int i=1; i<=rim.Count; i++ )
			{
				var v=rim[(start+i)%rim.Count];
				strip.Add(v);
				if ( !corners.Contains(v.Position) ) continue;
				if ( strip.Count>2 && Area(strip).LengthSquared>0.000001f )
				{
					var side=Triangulate(strip,Area(strip).Normal);
					if ( side!=null ) result.AddRange(side);
				}
				strip.Clear();
				strip.Add(v);
			}
			return result;
		}
		return null;
	}

	static Vector3 Area(List<HdVertex> ring)
	{
		var sum=Vector3.Zero;
		for ( int i=2; i<ring.Count; i++ )
			sum+=Vector3.Cross(ring[i-1].Position-ring[0].Position,ring[i].Position-ring[0].Position);
		return sum;
	}

	static List<(HdVertex,HdVertex,HdVertex)> Triangulate(List<HdVertex> polygon,Vector3 normal)
	{
		var result = new List<(HdVertex,HdVertex,HdVertex)>();
		float Side(Vector3 a,Vector3 b,Vector3 c) => Vector3.Dot(normal,Vector3.Cross(b-a,c-a));
		const float tolerance = 0.0001f;
		while ( polygon.Count>=3 )
		{
			int count=polygon.Count;
			int best=-1;
			float score=float.PositiveInfinity;
			for ( int i=0; i<count; i++ )
			{
				var a=polygon[(i+count-1)%count]; var b=polygon[i]; var c=polygon[(i+1)%count];
				if ( Side(a.Position,b.Position,c.Position)<=tolerance ) continue;
				bool blocked=false;
				foreach ( var q in polygon )
				{
					var p=q.Position;
					if ( p==a.Position || p==b.Position || p==c.Position ) continue;
					if ( Side(a.Position,b.Position,p)>=-tolerance && Side(b.Position,c.Position,p)>=-tolerance &&
						Side(c.Position,a.Position,p)>=-tolerance ) { blocked=true; break; }
				}
				if ( blocked ) continue;
				var ab=b.Position-a.Position;
				var ac=c.Position-a.Position;
				float projected=Side(a.Position,b.Position,c.Position);
				float cost=(ab.LengthSquared+ac.LengthSquared+(ab-ac).LengthSquared)/projected;
				// Prefer diagonals running under the tile, not up into its slates.
				if ( normal.z>0.5f )
				{
					var n=Vector3.Cross(ab,ac).Normal;
					float intrusion=0;
					foreach ( var q in polygon )
						intrusion=Math.Max(intrusion,Vector3.Dot(n,a.Position-q.Position));
					cost+=intrusion*20;
				}
				if ( cost<score ) { score=cost; best=i; }
			}
			if ( best<0 ) return null;
			result.Add((polygon[(best+count-1)%count],polygon[best],polygon[(best+1)%count]));
			polygon.RemoveAt(best);
		}
		return result;
	}
}
