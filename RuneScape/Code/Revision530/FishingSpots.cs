namespace RuneScape;

public sealed partial class RegionStream
{
	// SpotManager.kt weights (2504,3497) twice but allows only one occupant.
	static readonly (int X,int Y)[] FishingLocations =
		[(2506,3494),(2504,3497),(2504,3497),(2500,3506),(2500,3509),(2500,3512),(2504,3516)];
	static readonly (int,int) FishingRegion = (FishingLocations[0].X>>6,FishingLocations[0].Y>>6);
	readonly Dictionary<Placement,TimeUntil> fishingSpots = new();
	TimeUntil nextSpotCheck;

	void StartFishingSpots(GameObject root)
	{
		fishingSpots.Clear();
		for ( int i=0; i<5; i++ ) SpawnSpot(root);
	}

	void SpawnSpot(GameObject root)
	{
		var open = FishingLocations.Where(p=>!fishingSpots.Keys.Any(k=>k.X==p.X && k.Y==p.Y)).ToArray();
		if ( open.Length==0 ) return;
		var (x,y) = open[Game.Random.Next(open.Length)];
		var spawn = new Placement(1176,x,y,0,false,-1);
		var pos = root.WorldPosition+WorldTerrain.Local((x&63)+0.5f,(y&63)+0.5f,0);
		var area = regions[FishingRegion];
		pos.z = WaterAt(pos) ?? area.Tiles[0,x&63,y&63].Height*WorldTerrain.Unit;
		fishingSpots[spawn] = Game.Random.Next(400,2000)*0.6f;
		pending.Enqueue((root,spawn,pos));
	}

	void UpdateFishingSpots()
	{
		nextSpotCheck = 0.6f;
		if ( !loaded.TryGetValue(FishingRegion,out var root) || !root.IsValid() ) return;
		foreach ( var (spawn,expires) in fishingSpots )
		{
			if ( !expires ) continue;
			fishingSpots.Remove(spawn);
			if ( actors.Remove(spawn,out var actor) && actor.IsValid() ) actor.Destroy();
			SpawnSpot(root);
			break;
		}
	}
}
