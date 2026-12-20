namespace RuneScape;

public sealed partial class RegionStream
{
	// Exceptional endpoints from the server's SpecialLadders. Coordinates
	// identify the origin tile, not the centre of a multi-tile model.
	internal static readonly Dictionary<(int,int,int),(int X,int Y,int Plane)> Special = new()
	{
		[(2567,5185,0)] = (3166,9623,0),
		[(2821,2996,0)] = (2838,9387,0),
		[(2838,9388,0)] = (2820,2996,0),
		[(3230,9904,0)] = (3231,3504,0),
		[(3230,3508,0)] = (3229,9904,0),
		[(2556,9844,0)] = (2557,3444,0),
		[(2644,3657,0)] = (2631,10006,0),
		[(2665,10037,0)] = (2649,3661,0),
		[(3240,3575,0)] = (1675,5599,0),
		[(1673,5598,0)] = (3242,3574,0),
		[(3230,3241,0)] = (3290,4936,0),
		[(3290,4935,0)] = (3230,3240,0),
		[(2406,10188,0)] = (2397,3811,0),
		[(2397,3812,0)] = (2405,10188,0),
		[(2373,3800,2)] = (2374,3800,0),
		[(2373,3800,0)] = (2374,3800,2),
		[(3358,2971,0)] = (3359,9354,0),
		[(3358,9352,0)] = (3358,2970,0),
		[(3284,3186,0)] = (3284,3190,1),
		[(3284,3190,1)] = (3284,3186,0),
		[(3311,3187,0)] = (3314,3187,1),
		[(3314,3187,1)] = (3310,3187,0),
		[(3325,3142,0)] = (3325,3139,1),
		[(3325,3139,1)] = (3325,3143,0),
		[(3299,9318,0)] = (3303,2897,0),
		[(3304,2897,0)] = (3299,9317,0),
		[(2629,5072,0)] = (2548,3421,0),
		[(2572,9631,0)] = (2572,3230,0),
		[(3118,3244,0)] = (3118,9643,0),
		[(3118,9643,0)] = (3118,3243,0),
		[(3084,3272,0)] = (3085,9672,0),
		[(3084,9672,0)] = (3084,3271,0),
		[(2895,3513,0)] = (2897,3513,1),
		[(2417,3490,0)] = (2418,3492,1),
		[(2418,3491,1)] = (2419,3491,0),
		[(1799,4387,2)] = (1799,4388,1),
		[(2960,3338,1)] = (2959,3339,2),
		[(2960,3339,2)] = (2960,3340,1),
		[(2419,3080,1)] = (2419,3077,0),
		[(2428,3081,1)] = (2430,3080,2),
		[(2417,3077,0)] = (2416,3075,0),
		[(2417,3075,0)] = (2417,3078,0),
		[(2374,3133,3)] = (2374,3130,2),
		[(2380,3129,0)] = (2379,3127,1),
		[(2382,3130,0)] = (2383,3132,0),
		[(2382,3132,0)] = (2382,3129,0),
		[(2837,9927,0)] = (2837,3527,0),
		[(2823,9930,0)] = (2823,3529,0),
		[(3018,3232,0)] = (2962,9650,0),
		[(2962,9651,0)] = (3018,3231,0),
		[(2816,3352,1)] = (2817,3352,0),
		[(3415,3490,0)] = (3415,3491,1),
		[(3415,3491,1)] = (3414,3491,0),
		[(3415,3486,1)] = (3414,3486,0),
		[(3681,3498,0)] = (3682,9961,0),
		[(3682,9962,0)] = (3681,3497,0),
		[(2597,3107,1)] = (2597,3107,0),
		[(2597,3107,0)] = (2597,3107,1),
		[(2715,3472,1)] = (2714,3472,3),
		[(2715,3472,3)] = (2714,3472,1),
	};

	string sign;
	TimeUntil signTime;
	static bool TravelAction(string action) => action.ToLowerInvariant() is
		"climb" or "climb-up" or "climb-down" or "enter" or "exit" or "descend" or "ascend" or "go-through";

	internal void Use(PlayerController player,CatalogEntry entry,(int X,int Y,int Plane) tile,string action)
	{
		if ( !player.IsValid() ) return;
		if ( Portals.TryGetValue(entry.Id,out var target) && (TravelAction(action) || action.Equals("Use",StringComparison.OrdinalIgnoreCase)) )
		{
			Go(player,target);
			return;
		}
		if ( Special.TryGetValue(tile,out var dest) && (TravelAction(action) || action.Equals("Use",StringComparison.OrdinalIgnoreCase)) )
		{
			Go(player,(dest.X,dest.Y),dest.Plane);
			return;
		}
		if ( action.ToLowerInvariant() is "climb" or "climb-up" or "climb-down" or "ascend" or "descend" )
		{
			int step = action.ToLowerInvariant() is "descend" or "climb-down" ? -1 : 1;
			int plane = tile.Plane+step;
			int y = tile.Y;
			if ( tile.Plane == 0 && (step < 0 || y >= 6400) )
			{
				y -= step*6400;
				plane = 0;
			}
			if ( plane is >=0 and <4 && y >= 0 && reader.Region($"m{tile.X>>6}_{y>>6}") >= 0 )
			{
				var area = regions.GetValueOrDefault((tile.X>>6,y>>6));
				if ( area == null || area.Locations.Any(o => o.Plane == plane &&
					Math.Abs(o.X-(tile.X&63)) <= 3 && Math.Abs(o.Y-(y&63)) <= 3 &&
					mount.Objects.TryGetValue(o.Id,out var other) && other.Actions.Any(TravelAction)) )
				{
					Go(player,(tile.X,y),plane);
					return;
				}
			}
		}
		if ( action.Equals("Read",StringComparison.OrdinalIgnoreCase) && entry.Id == 18493 )
		{
			var headings = Interface(135);
			var directions = (tile.X,tile.Y) switch
			{
				(3235,3228) => "North to Fred's farm and the windmill. South to Lumbridge Swamp. East across the bridge to Al Kharid or Varrock. West to the castle and Draynor.",
				(3261,3230) => "North to Varrock. South to the River Lum. East to the Al Kharid toll gate. West to Lumbridge.",
				(2983,3278) => "North to Falador. South to Rimmington. East to Port Sarim. West to the Crafting Guild.",
				(3107,3296) => "North to Draynor Manor. South to Draynor Village and the Wizards' Tower. East to Lumbridge. West to Port Sarim.",
				_ => "Unknown in all directions."
			};
			sign = directions;
			if ( headings.Length > 0 && Debugging ) Log.Info(string.Join(" | ",headings));
			signTime = 8;
			return;
		}
		if ( action.Equals("Bank",StringComparison.OrdinalIgnoreCase) )
		{
			var text = Interface(762);
			sign = "Bank — "+string.Join(" ",text.Take(3));
			signTime = 5;
			if ( Debugging ) Log.Warning("Interface 762: bank inventory and transactions are unavailable.");
			return;
		}
		if ( Debugging ) Log.Warning($"Missing interaction or interface for {action} {entry.Title} at {tile}");
	}
	string[] Interface(int id)
	{
		try { return new RuneScript(mount.Reader()).Open(id).ToArray(); }
		catch ( Exception ex )
		{
			if ( Debugging ) Log.Warning($"Missing interface {id}: {ex.Message}");
			return [];
		}
	}
}
