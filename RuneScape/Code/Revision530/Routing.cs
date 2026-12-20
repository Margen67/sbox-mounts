namespace RuneScape;

public sealed partial class RuneNpc
{
	TimeUntil retry, checkProgress, wait;
	Vector3 previous, goal, waypoint;
	bool valid;
	PlayerController pursuing;

	bool Stalled()
	{
		if ( !wait ) return true;
		if ( !checkProgress ) return false;
		bool blocked = current=="walk" && (WorldPosition-previous).WithZ(0).Length<2;
		previous = WorldPosition;
		checkProgress = 0.45f;
		if ( blocked )
		{
			walking = false;
			wait = 0.6f;
			retry = 0;
		}
		return blocked;
	}

	bool Route(PlayerController target,out Vector3 direction)
	{
		var delta = target.WorldPosition-WorldPosition;
		direction = delta.WithZ(0).Normal;
		if ( delta.Length<=Reach && Visible(target) ) return true;
		if ( !Mobile || Math.Abs(delta.z)>24+delta.WithZ(0).Length*0.65f ) return false;
		if ( !retry && target==pursuing && goal.Distance(target.WorldPosition)<20 &&
			(!valid || (waypoint-WorldPosition).WithZ(0).Length>5) )
		{
			direction = (waypoint-WorldPosition).WithZ(0).Normal;
			return valid;
		}
		pursuing = target;
		goal = target.WorldPosition;
		retry = 0.42f;
		valid = FindStep(goal,out waypoint);
		direction = (waypoint-WorldPosition).WithZ(0).Normal;
		return valid;
	}

	// Use a bounded best-first search only when an unobstructed straight
	// approach fails. Each edge sweeps the movement hull and samples support.
	bool FindStep(Vector3 target,out Vector3 next)
	{
		next = target;
		bool Straight(Vector3 start)
		{
			var delta = target-start;
			int count = Math.Max(1,(int)Math.Ceiling(delta.Length/18));
			if ( !ClearPath(start,delta) ) return false;
			for ( int i=1; i<count; i++ )
				if ( !SafeStep(start+delta*(i/(float)count)) ) return false;
			return true;
		}
		if ( Straight(WorldPosition) ) return true;
		var queue = new PriorityQueue<(int X,int Y,Vector3 Position,Vector3 First,int Steps),float>();
		var seen = new HashSet<(int,int)> { (0,0) };
		queue.Enqueue((0,0,WorldPosition,default,0),0);
		float stride = WorldTerrain.TileSize*0.5f;
		for ( int visited=0; visited<32 && queue.TryDequeue(out var node,out _); visited++ )
		{
			if ( node.Steps>0 && Straight(node.Position) ) { next = node.First; return true; }
			if ( node.Steps>=12 ) continue;
			for ( int i=0; i<4; i++ )
			{
				int dx = i==0 ? 1 : i==1 ? -1 : 0, dy = i==2 ? 1 : i==3 ? -1 : 0;
				var key = (node.X+dx,node.Y+dy);
				if ( seen.Contains(key) ) continue;
				var step = new Vector3(dx,dy,0)*stride;
				var point = node.Position+step;
				if ( !ClearPath(node.Position,step) || !SafeStep(point) ) continue;
				if ( !Swimmer )
				{
					var hit = Scene.Trace.Ray(point+Vector3.Up*18,point-Vector3.Up*24)
						.IgnoreGameObjectHierarchy(GameObject).WithoutTags("trigger","playercontroller","npc").Run();
					if ( !hit.Hit ) continue;
					point = hit.EndPosition;
				}
				seen.Add(key);
				queue.Enqueue((key.Item1,key.Item2,point,node.Steps==0 ? point : node.First,node.Steps+1),
					point.Distance(target)+stride*(node.Steps+1));
			}
		}
		return false;
	}
}
