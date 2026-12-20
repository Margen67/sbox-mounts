namespace RuneScape;

public sealed partial class RegionStream
{
	[ConVar("rs.debug_distance",ConVarFlags.Saved,Min=1)]
	public static float DebugDistance { get; set; } = 320;
	static bool debug;
	[ConCmd("rs.debug")]
	public static void DebugIds( string argument = null )
	{
		if ( !string.IsNullOrEmpty(argument) )
		{
			Log.Error("Usage: rs.debug (no arguments). Set label range with rs.debug_distance <units>.");
			return;
		}
		if ( Game.ActiveScene?.GetAllComponents<RegionStream>().Any(s => s.Active) != true )
		{
			Log.Error("rs.debug requires a loaded 2009Scape map.");
			return;
		}
		debug = !debug;
		Log.Info(debug ? $"2009Scape ID labels on within {DebugDistance} units (rs.debug_distance)." : "2009Scape ID labels off.");
	}

	readonly Dictionary<PlayerController,Vector3> safe = new();
	readonly Dictionary<PlayerController,(int X,int Y)> travel = new();

	// WizardGuildPortals.kt and Altar.java / MysteriousRuin.java.
	// Scripted portals must opt in with an exact destination.
	internal static readonly Dictionary<int,(int X,int Y)> Portals = new()
	{
		[2156] = (3109,3159), [2157] = (2907,3333), [2158] = (2703,3406),
		[2465] = (2983,3292), [2466] = (2980,3514), [2467] = (3183,3163),
		[2468] = (3304,3475), [2469] = (3312,3253), [2470] = (3051,3443),
		[2471] = (2406,4375), [2472] = (2857,3379), [2473] = (2869,3021),
		[2474] = (3059,3590), [2475] = (1862,4639), [2477] = (3561,9779)
	};

	static bool IsDoor( CatalogEntry obj ) => obj.Opens && obj.Name != null &&
		(obj.Name.Contains("door",StringComparison.OrdinalIgnoreCase) || obj.Name.Contains("gate",StringComparison.OrdinalIgnoreCase))
		&& !obj.Name.Contains("trapdoor",StringComparison.OrdinalIgnoreCase);

	static byte SurfaceFor( CatalogEntry obj )
	{
		var name = obj.Name?.ToLowerInvariant() ?? "";
		if ( name.Contains("iron") || name.Contains("metal") || name.Contains("anvil") ) return 2;
		if ( name.Contains("window") || name.Contains("glass") ) return 5;
		if ( name.Contains("carpet") || name.Contains("curtain") ) return 6;
		if ( IsDoor(obj) || name.Contains("wood") || name.Contains("tree") || name is "chair" or "table" or "fence" or "crate" or "barrel" ) return 1;
		return 0;
	}

	[ConCmd("rs.teleport")]
	public static void Teleport( string region, int y = -1 )
	{
		var scene = Game.ActiveScene;
		var stream = scene?.GetAllComponents<RegionStream>().FirstOrDefault();
		var player = scene?.GetAllComponents<PlayerController>().FirstOrDefault(p => p.Active && !p.IsProxy);
		if ( !stream.IsValid() || !player.IsValid() ) return;
		if ( WorldMap.Places.TryGetValue(region,out var tile) ) stream.Go(player,tile);
		else if ( int.TryParse(region,out int x) && x >= 0 && x <= 65535 )
		{
			if ( y < 0 ) (x,y) = (x>>8,x&255);
			if ( x <= 255 && y <= 255 ) stream.Go(player,(x*64+32,y*64+32));
		}
		else Log.Info("rs.teleport Lumbridge | rs.teleport 50 50 | rs.teleport 12850");
	}

	internal void Go( PlayerController player,(int X,int Y) dest )
	{
		if ( reader.Region($"m{dest.X>>6}_{dest.Y>>6}") < 0 ) { Log.Warning("Missing region"); return; }
		travel[player] = dest;
		refresh = 0;
	}

	bool Ready( (int,int) key ) => loaded.TryGetValue(key,out var root) && root.IsValid();

	void UpdateTravel()
	{
		foreach ( var (player,dest) in travel.ToArray() )
		{
			if ( !player.IsValid() ) { travel.Remove(player); continue; }
			var key = (dest.X>>6,dest.Y>>6);
			if ( !loaded.ContainsKey(key) ) continue;
			travel.Remove(player);
			if ( !Ready(key) ) { Log.Warning("Destination failed to load"); continue; }
			var terrain = new WorldTerrain(mount,regions,key.Item1,key.Item2);
			for ( int r = 0; r < 32; r++ )
			{
				bool found = false;
				for ( int i = -r; i <= r && !found; i++ )
				for ( int j = -r; j <= r && !found; j++ )
				{
					int x = (dest.X&63)+i, y = (dest.Y&63)+j;
					if ( Math.Max(Math.Abs(i),Math.Abs(j)) != r || (uint)x >= 64 || (uint)y >= 64 ) continue;
					var pos = WorldTerrain.Origin(key.Item1,key.Item2)+WorldTerrain.Local(x+0.5f,y+0.5f,terrain.Height(x+0.5f,y+0.5f,0));
					var hit = Scene.Trace.Ray(pos+Vector3.Up*16,pos-Vector3.Up*18).WithTag("rs_ground").Run();
					if ( !hit.Hit || hit.Normal.z < 0.65f || WaterAt(pos).HasValue ) continue;
					pos = hit.EndPosition+Vector3.Up*2;
					if ( Scene.Trace.Ray(pos+Vector3.Up*14,pos+Vector3.Up*58).Radius(13).WithoutTags("trigger").IgnoreGameObjectHierarchy(player.GameObject).Run().Hit ) continue;
					safe[player] = player.WorldPosition = pos;
					player.Body.Velocity = Vector3.Zero;
					player.Transform.ClearInterpolation();
					found = true;
				}
				if ( found ) break;
				if ( r == 31 ) Log.Warning("No clear landing in region");
			}
		}
	}

	protected override void OnFixedUpdate()
	{
		foreach ( var gone in safe.Keys.Where(p => !p.IsValid()).ToArray() ) safe.Remove(gone);
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !player.Active || player.IsProxy ) continue;
			var pos = player.WorldPosition;
			if ( Ready(Region(pos)) ) { safe[player] = pos; continue; }
			if ( !safe.TryGetValue(player,out var last) ) safe[player] = last = pos;
			player.WorldPosition = last;
			if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
			player.Transform.ClearInterpolation();
		}
	}

	internal float? WaterAt( Vector3 pos )
	{
		var key = Region(pos);
		if ( !regions.TryGetValue(key,out var area) || area == null ) return null;
		var local = (pos-WorldTerrain.Origin(key.Item1,key.Item2))/WorldTerrain.TileSize;
		int x = Math.Clamp((int)local.y,0,63), y = Math.Clamp((int)-local.x,0,63);
		return Water(area.Tiles[0,x,y]) ? area.Tiles[0,x,y].Height*WorldTerrain.Unit : null;
	}

	bool Water( RegionData.Tile tile ) => mount.Floors.Over.TryGetValue(tile.Overlay,out var floor)
		&& mount.Floors.Effects.GetValueOrDefault(floor.Texture) == 4;

	void AddWater( GameObject root, RegionData area )
	{
		if ( area.Bed == null ) return;
		for ( int y = 0; y < 64; y++ )
		for ( int x = 0; x < 64; x++ )
		{
			var tile = area.Tiles[0,x,y];
			if ( !Water(tile) ) continue;
			int start = x, bottom = area.Bed[x,y].Height;
			while ( x < 63 && Water(area.Tiles[0,x+1,y]) && area.Tiles[0,x+1,y].Height == tile.Height )
				bottom = Math.Min(bottom,area.Bed[++x,y].Height);
			if ( bottom >= tile.Height ) continue;
			var water = new GameObject(root,true,"Water");
			water.Tags.Add("water","trigger");
			water.LocalPosition = WorldTerrain.Local((start+x+1)*0.5f,y+0.5f,(tile.Height+bottom)*0.5f);
			var box = water.AddComponent<BoxCollider>();
			box.IsTrigger = true;
			box.Scale = new Vector3(128,128*(x-start+1),tile.Height-bottom)*WorldTerrain.Unit;
			// WaterBody also renders a rectangular surface over the cache shoreline.
#pragma warning disable CS0618
			water.AddComponent<WaterVolume>();
#pragma warning restore CS0618
		}
	}

	void DrawLabels()
	{
		if ( !debug || !Scene.Camera.IsValid() ) return;
		var camera = Scene.Camera;
		var occupied = new HashSet<(int,int)>();
		void Label( Vector3 pos,string text )
		{
			if ( camera.WorldPosition.Distance(pos) > DebugDistance ) return;
			var screen = camera.BBoxToScreenPixels(new BBox(pos-1,pos+1),out var behind).Center;
			if ( behind || screen.x < 0 || screen.y < 0 || screen.x >= Screen.Width || screen.y >= Screen.Height ) return;
			int width = Math.Max(1,(int)(Screen.Width/180));
			int columns = Math.Clamp((text.Length*8+179)/180,1,width);
			int x = Math.Clamp((int)screen.x/180,0,width-columns), y = (int)screen.y/16;
			for ( int i = 0; i < Screen.Height/16; i++ )
			{
				int row = (y+i)%(int)(Screen.Height/16);
				bool busy = false;
				for ( int j = 0; j < columns; j++ ) busy |= occupied.Contains((x+j,row));
				if ( busy ) continue;
				for ( int j = 0; j < columns; j++ ) occupied.Add((x+j,row));
				Scene.DebugOverlay.ScreenText(new Vector2(x*180,row*16),text,12,TextFlag.LeftTop,Color.White,0);
				break;
			}
		}
		foreach ( var npc in Scene.GetAllComponents<RuneNpc>() )
			if ( mount.Npcs.TryGetValue(npc.DefinitionId,out var definition) )
				Label(npc.WorldPosition+Vector3.Up*npc.EyeHeight,$"N {definition.Id} M {string.Join(",",definition.Models)}");
		foreach ( var (spawn,actor) in actors )
			if ( actor.IsValid() && mount.Npcs[spawn.Id].ObjectNpc )
				Label(actor.WorldPosition+Vector3.Up*32,$"N {spawn.Id} M {string.Join(",",mount.Npcs[spawn.Id].Models)}");
		foreach ( var (key,items) in labels )
		{
			var origin = WorldTerrain.Origin(key.Item1,key.Item2);
			foreach ( var item in items ) Label(origin+item.Position,item.Label);
		}
	}
}

public sealed class WorldAction : Component, Component.IPressable
{
	int id;
	Vector3 hinge, closed;
	Rotation rotation;
	bool open;

	internal void Setup( int objectId,List<Vector3> points )
	{
		id = objectId;
		closed = LocalPosition;
		rotation = LocalRotation;
		if ( points.Count == 0 ) return;
		var bounds = BBox.FromPoints(points);
		hinge = bounds.Size.x > bounds.Size.y ? bounds.Center.WithX(bounds.Mins.x) : bounds.Center.WithY(bounds.Mins.y);
	}

	bool IPressable.CanPress( IPressable.Event e ) => true;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		new IPressable.Tooltip(RegionStream.Portals.ContainsKey(id) ? "Enter" : open ? "Close" : "Open","door_front",null);
	bool IPressable.Press( IPressable.Event e )
	{
		var player = e.Source.GameObject.Root.GetComponent<PlayerController>();
		if ( !player.IsValid() ) return false;
		if ( RegionStream.Portals.TryGetValue(id,out var tile) )
			Scene.GetAllComponents<RegionStream>().First().Go(player,tile);
		else
		{
			open = !open;
			LocalRotation = open ? rotation*Rotation.FromYaw(90) : rotation;
			LocalPosition = closed + rotation*hinge - LocalRotation*hinge;
		}
		return true;
	}
}
