namespace RuneScape;

public sealed partial class RegionStream
{
	[ConVar("rs.debug_ids_distance",ConVarFlags.Saved,Min=1,Max=8192)]
	public static float DebugDistance { get; set; } = 320;
	static string debugSurface = "";
	[ConVar("rs.debug_ids_surface", Help="Filter debug IDs by surface. Use default for unassigned faces or off to clear.")]
	public static string DebugSurface
	{
		get => debugSurface;
		set
		{
			var name = (value ?? "").Trim().ToLowerInvariant();
			debugSurface = name=="off" ? "" : name;
		}
	}
	static string filters = "";
	static string[] selections = [];
	[ConVar("rs.debug_ids", Help="Comma-separated objects, entities, models, colors (vertex_colors), textures, npcs or all. Use off to clear.")]
	public static string DebugIds
	{
		get => filters;
		set
		{
			var ids = (value ?? "").ToLowerInvariant().Split(',',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
			if ( ids.Length == 1 && ids[0] is "off" or "none" ) ids = [];
			if ( ids.Any(x => x is not ("all" or "colors" or "vertex_colors" or "models" or "objects" or "entities" or "textures" or "npcs")) )
			{
				Log.Error("rs.debug_ids expects models,colors,vertex_colors,npcs,entities,objects,textures or all. Use off to clear.");
				return;
			}
			selections = ids.Distinct().ToArray();
			filters = string.Join(",",selections);
		}
	}
	internal static bool Debugging => filters.Length > 0;
	static string Named(int id,string name) => string.IsNullOrWhiteSpace(name) || name == "null" ? id.ToString() : $"{id} ({name})";

	[ConCmd("rs.getpos")]
	public static void PositionReport()
	{
		var scene = Game.ActiveScene;
		var player = scene?.GetAllComponents<PlayerController>().FirstOrDefault(p => p.Active && !p.IsProxy);
		if ( !player.IsValid() || !scene.Camera.IsValid() ) { Log.Warning("No active player or camera."); return; }
		var pos = player.WorldPosition;
		int x = (int)MathF.Floor(3232+pos.y/WorldTerrain.TileSize), y = (int)MathF.Floor(3232-pos.x/WorldTerrain.TileSize);
		int plane = 0;
		var stream = scene.GetAllComponents<RegionStream>().FirstOrDefault();
		if ( stream.IsValid() && stream.regions.GetValueOrDefault(Region(pos)) is { } area )
			plane = Enumerable.Range(0,4).MinBy(p=>Math.Abs(area.Tiles[p,x&63,y&63].Height*WorldTerrain.Unit-pos.z));
		Log.Info($"Tile {x},{y},{plane} | region {x>>6},{y>>6} ({((x>>6)<<8)+(y>>6)}) | local {x&63},{y&63} | position {pos} | camera {scene.Camera.WorldPosition} | view Pitch = {scene.Camera.WorldRotation.Angles().pitch:F2}, Yaw = {scene.Camera.WorldRotation.Angles().yaw:F2}");
	}

	readonly Dictionary<PlayerController,Vector3> safe = new();
	readonly Dictionary<PlayerController,(int X,int Y,int Plane)> travel = new();

	// WizardGuildPortals.kt and Altar.java / MysteriousRuin.java.
	// Scripted portals must opt in with an exact destination.
	internal static readonly Dictionary<int,(int X,int Y)> Portals = new()
	{
		[2156] = (3109,3159), [2157] = (2907,3333), [2158] = (2703,3406),
		[2465] = (2983,3292), [2466] = (2980,3514), [2467] = (3183,3163),
		[2468] = (3304,3475), [2469] = (3312,3253), [2470] = (3051,3443),
		[2471] = (2406,4375), [2472] = (2857,3379), [2473] = (2869,3021),
		[2474] = (3059,3590), [2475] = (1862,4639), [2477] = (3561,9779),
		// LumbridgeSwampHoleListener, IsafdarListeners and TrollweissListeners.
		[5947] = (3168,9572), [5946] = (3169,3173), [4006] = (2314,9624), [4007] = (2312,3217),
		[5012] = (2799,10134), [5013] = (2796,3719), [5007] = (2803,10187), [32743] = (2822,3744),
		[33185] = (2778,3869), [5009] = (2772,10232)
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
	public static void Teleport( string region, int y = -1, int plane = 0 ) => Destination(region,y,plane,false);

	[ConCmd("rs.setspawn")]
	public static void SetSpawn(string region = "", int y = -1, int plane = 0) => Destination(region,y,plane,true);

	readonly Dictionary<Guid,(Vector3? Position,Angles View,int X,int Y,int Plane)> spawns = new();
	readonly Dictionary<Guid,Guid> deadPlayers = new();

	void IDamageable.IEvents.OnDied(IDamageable.DeathEvent death)
	{
		var player = death.Victim.GetComponent<PlayerController>();
		if ( !player.IsValid() || !Networking.IsHost ) return;
		var owner = player.Network.Owner?.Id ?? Guid.Empty;
		if ( player.IsProxy ) NotifyDeath(owner,player.GameObject.Id);
		else deadPlayers[owner] = player.GameObject.Id;
	}

	[Rpc.Broadcast(NetFlags.HostOnly | NetFlags.Reliable)]
	static void NotifyDeath(Guid owner,Guid previous)
	{
		if ( Connection.Local?.Id != owner ) return;
		var stream = Game.ActiveScene?.GetAllComponents<RegionStream>().FirstOrDefault();
		if ( stream.IsValid() ) stream.deadPlayers[owner] = previous;
	}

	void Respawn(PlayerController controller)
	{
		var owner = controller.Network.Owner?.Id ?? Guid.Empty;
		if ( !deadPlayers.TryGetValue(owner,out var previous) || previous==controller.GameObject.Id ) return;
		deadPlayers.Remove(owner);
		if ( !spawns.TryGetValue(owner,out var spawn) ) return;
		if ( spawn.Position is { } pos )
		{
			safe[controller] = controller.WorldPosition = pos;
			controller.EyeAngles = spawn.View;
			controller.Transform.ClearInterpolation();
		}
		else Go(controller,(spawn.X,spawn.Y),spawn.Plane);
	}

	static void Destination(string region,int y,int plane,bool spawn)
	{
		if ( !spawn && string.IsNullOrWhiteSpace(region) ) { Log.Warning("Expected a region name, ID, or coordinates"); return; }
		if ( region.Contains(',') || region.Contains('_') )
		{
			var fields = region.Split([',','_'],StringSplitOptions.TrimEntries);
			int floor = y < 0 ? plane : y;
			if ( fields.Length is < 2 or > 3 || !int.TryParse(fields[0],out _) ||
				!int.TryParse(fields[1],out y) || y < 0 ||
				fields.Length == 3 && !int.TryParse(fields[2],out floor) )
			{
				Log.Warning("Expected x,y[,floor] or x_y[_floor]");
				return;
			}
			region = fields[0];
			plane = floor;
		}
		var scene = Game.ActiveScene;
		var stream = scene?.GetAllComponents<RegionStream>().FirstOrDefault();
		var player = scene?.GetAllComponents<PlayerController>().FirstOrDefault(p => p.Active && !p.IsProxy);
		if ( !stream.IsValid() || !player.IsValid() || stream.reader==null ) return;
		var owner = player.Network.Owner?.Id ?? Guid.Empty;
		if ( spawn && string.IsNullOrWhiteSpace(region) )
		{
			stream.spawns[owner] = (player.WorldPosition,player.EyeAngles,0,0,0);
			return;
		}
		if ( spawn && region.Equals("reset",StringComparison.OrdinalIgnoreCase) )
		{
			stream.spawns.Remove(owner);
			return;
		}
		void Apply((int X,int Y) dest,int level)
		{
			if ( !spawn ) stream.Go(player,dest,level);
			else if ( stream.reader.Region($"m{dest.X>>6}_{dest.Y>>6}") < 0 ) Log.Warning("Missing region");
			else stream.spawns[owner] = (null,default,dest.X,dest.Y,level);
		}
		if ( WorldMap.Places.TryGetValue(region.Replace(" ",""),out var tile) ) Apply(tile,WorldMap.Plane(region));
		else if ( int.TryParse(region,out int x) && x >= 0 && x <= 65535 )
		{
			if ( y < 0 ) (x,y) = (x>>8,x&255);
			if ( (uint)plane > 3 || x >= 16384 || y >= 16384 ) { Log.Warning("Invalid tile or floor"); return; }
			if ( x <= 255 && y <= 255 ) Apply((x*64+32,y*64+32),plane);
			else Apply((x,y),plane);
		}
		else Log.Info("rs.teleport Lumbridge | rs.teleport 50 50 | rs.teleport 12850 | rs.teleport 3218 3283 [floor]");
	}

	internal void Go( PlayerController player,(int X,int Y) dest,int plane = 0 )
	{
		if ( reader.Region($"m{dest.X>>6}_{dest.Y>>6}") < 0 ) { Log.Warning("Missing region"); return; }
		travel[player] = (dest.X,dest.Y,plane);
		var key = (dest.X>>6,dest.Y>>6);
		if ( Ready(key) ) UpdateTravel();
		else
		{
			var z = regions.GetValueOrDefault(key)?.Tiles[plane,dest.X&63,dest.Y&63].Height ?? plane*240;
			safe[player] = player.WorldPosition = WorldTerrain.Origin(key.Item1,key.Item2)+WorldTerrain.Local((dest.X&63)+0.5f,(dest.Y&63)+0.5f,z);
			if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
			player.Transform.ClearInterpolation();
		}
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
					var pos = WorldTerrain.Origin(key.Item1,key.Item2)+WorldTerrain.Local(x+0.5f,y+0.5f,terrain.Height(x+0.5f,y+0.5f,dest.Plane));
					var hit = Scene.Trace.Ray(pos+Vector3.Up*16,pos-Vector3.Up*18).WithTag("rs_ground").Run();
					if ( !hit.Hit || hit.Normal.z < 0.65f || WaterAt(pos) is float level && hit.EndPosition.z <= level+1 ) continue;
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

	internal readonly List<PlayerController> Players = new();
	protected override void OnFixedUpdate()
	{
		Players.Clear();
		foreach ( var gone in safe.Keys ) if ( !gone.IsValid() ) safe.Remove(gone);
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !player.Active ) continue;
			Players.Add(player);
			if ( player.IsProxy ) continue;
			Respawn(player);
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
		if ( !Water(area.Tiles[0,x,y]) ) return null;
		var terrain = new WorldTerrain(mount,regions,key.Item1,key.Item2);
		float level = terrain.WaterLevel(x,y);
		return area.Bed!=null && terrain.Height(local.y,-local.x,-1)>=level ? null : level*WorldTerrain.Unit;
	}

	bool Water( RegionData.Tile tile ) => mount.Floors.Over.TryGetValue(tile.Overlay,out var floor)
		&& mount.Floors.Effects.GetValueOrDefault(floor.Texture) == 4;

	void AddWater( GameObject root, RegionData area,int rx,int ry )
	{
		if ( area.Bed == null ) return;
		var terrain = new WorldTerrain(mount,regions,rx,ry);
		for ( int y = 0; y < 64; y++ )
		for ( int x = 0; x < 64; x++ )
		{
			var tile = area.Tiles[0,x,y];
			if ( !Water(tile) ) continue;
			float level = terrain.WaterLevel(x,y);
			int start = x, bottom = area.Bed[x,y].Height;
			while ( x < 63 && Water(area.Tiles[0,x+1,y]) && terrain.WaterLevel(x+1,y)==level )
				bottom = Math.Min(bottom,area.Bed[++x,y].Height);
			if ( bottom >= level ) continue;
			var water = new GameObject(root,true,"Water");
			water.Tags.Add("water","trigger");
			water.LocalPosition = WorldTerrain.Local((start+x+1)*0.5f,y+0.5f,(level+bottom)*0.5f);
			var box = water.AddComponent<BoxCollider>();
			box.IsTrigger = true;
			box.Scale = new Vector3(128,128*(x-start+1),level-bottom)*WorldTerrain.Unit;
			// WaterBody also renders a rectangular surface over the cache shoreline.
#pragma warning disable CS0618
			water.AddComponent<WaterVolume>();
#pragma warning restore CS0618
		}
	}

	ScreenPanel idScreen;
	readonly List<Sandbox.UI.Label> captions = new();
	string cachedSurface;
	readonly Dictionary<(int Model,int Entry,bool Npc),(bool Match,string Textures,string[] Colors)> debugFaces = new();

	void DrawLabels()
	{
		if ( !Scene.Camera.IsValid() || Screen.Height < 16 || Screen.Width < 1 ) return;
		var camera = Scene.Camera;
		if ( !Debugging && !Input.MouseCursorVisible && (sign == null || signTime) && !idScreen.IsValid() ) return;
		var ids = selections;
		bool colors = ids.Contains("colors") || ids.Contains("vertex_colors") || ids.Contains("all");
		bool textures = ids.Contains("textures") || ids.Contains("all");
		bool inspect = Debugging && (textures || colors || debugSurface.Length>0);
		if ( !inspect || cachedSurface!=debugSurface )
		{
			if ( debugFaces.Count>0 ) debugFaces.Clear();
			cachedSurface = debugSurface;
		}
		bool decoded = false;
		bool Show(string id) => ids.Contains("all") || ids.Contains(id);
		var draws = new List<(string Text,Vector2 Position,Color Tint)>();
		void Print(string text,Vector2 pos,Color color) => draws.Add((text,pos,color));
		void Paint()
		{
			if ( !idScreen.IsValid() )
			{
				if ( draws.Count == 0 ) return;
				var root = new GameObject(GameObject,true,"RuneScape HUD");
				root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				idScreen = root.AddComponent<ScreenPanel>();
				captions.Clear();
			}
			var panel = idScreen.GetPanel();
			if ( panel == null ) return;
			for ( int i=0; i<Math.Max(draws.Count,captions.Count); i++ )
			{
				if ( i>=captions.Count )
				{
					var label = new Sandbox.UI.Label { Parent = panel };
					label.Style.Position = Sandbox.UI.PositionMode.Absolute;
					label.Style.PointerEvents = Sandbox.UI.PointerEvents.None;
					label.Style.FontFamily = "Arial";
					label.Style.FontWeight = 700;
					label.Style.TextStrokeWidth = 2;
					label.Style.TextStrokeColor = Color.Black;
					label.Style.TextAlign = Sandbox.UI.TextAlign.Center;
					captions.Add(label);
				}
				var line = captions[i];
				line.Style.Display = i<draws.Count ? Sandbox.UI.DisplayMode.Flex : Sandbox.UI.DisplayMode.None;
				if ( i>=draws.Count ) continue;
				var (text,pos,color) = draws[i];
				line.Text = text;
				line.Style.FontSize = 14*panel.ScaleFromScreen;
				line.Style.FontColor = color;
				line.Style.TextStrokeColor = Color.Black.WithAlpha(color.a);
				line.Style.Width = 1200*panel.ScaleFromScreen;
				line.Style.Left = (pos.x-600)*panel.ScaleFromScreen;
				line.Style.Top = (pos.y-9)*panel.ScaleFromScreen;
			}
		}

		if ( sign != null && !signTime ) Print(sign,Screen.Size*0.5f,Color.Yellow);
		var pendingLabels = new List<(Vector2 Pixel,float Height,float HalfWidth,string Text,Color Tint)>();
		void Label(Vector3 pos,string details,int[] models,CatalogEntry entry,NpcDefinition npc = null)
		{
			if ( models.Length==0 || camera.WorldPosition.Distance(pos)>DebugDistance ) return;
			var screen = camera.BBoxToScreenPixels(new BBox(pos-0.1f,pos+0.1f),out var visible).Center;
			if ( !visible || screen.x<0 || screen.x>Screen.Width || screen.y<10 || screen.y+10>Screen.Height ) return;
			var sight = Scene.Trace.Ray(camera.WorldPosition,pos).WithoutTags("trigger","player").Run();
			bool blocked = sight.Hit && sight.EndPosition.Distance(pos)>WorldTerrain.TileSize*0.5f;
			var tint = Color.White.WithAlpha(blocked ? 0.45f : 1f);
			void Row(string text)
			{
				float half = text.Length*4.5f+6;
				if ( half*2>Screen.Width ) return;
				var pixel = new Vector2(Math.Clamp(screen.x,half,Screen.Width-half),screen.y);
				pendingLabels.Add((pixel,pos.z,half,text,tint));
			}
			foreach ( int model in models )
			{
				var prefix = $"M {model}";
				var title = details.Length==0 ? prefix : $"{prefix} {details}";
				if ( !inspect ) { Row(title); continue; }
				var key = (model,npc?.Id ?? entry.Id,npc!=null);
				if ( !debugFaces.TryGetValue(key,out var faces) )
				{
					// Never show an unverified label while a surface filter is active.
					if ( decoded ) continue;
					decoded = true;
					if ( debugFaces.Count>=2048 ) debugFaces.Clear();
					var rig = new CacheRig(mount.Reader(),npc,entry);
					debugFaces[key] = faces = rig.DebugFaces(model,mount.Floors,debugSurface);
				}
				if ( !faces.Match ) continue;
				if ( textures && faces.Textures.Length>0 ) title += $" T {faces.Textures}";
				else if ( !colors && !Show("models") && details.Length==0 ) continue;
				if ( !colors ) { Row(title); continue; }
				var palette = faces.Colors;
				for ( int i=0; i<palette.Length; i+=4 )
					Row((i==0 ? title : prefix)+" "+string.Join(" ",palette,i,Math.Min(4,palette.Length-i)));
			}
		}
		void StackLabels()
		{
			var placed = new List<(Vector2 Center,float Half)>();
			foreach ( var item in pendingLabels.OrderByDescending(l=>l.Height).ThenBy(l=>l.Text,StringComparer.Ordinal) )
			{
				var center = item.Pixel;
				foreach ( var other in placed )
					if ( Math.Abs(other.Center.x-center.x)<other.Half+item.HalfWidth && Math.Abs(other.Center.y-center.y)<19 )
						center.y = other.Center.y+19;
				if ( center.y+10>Screen.Height ) continue;
				int index = placed.Count;
				while ( index>0 && placed[index-1].Center.y>center.y ) index--;
				placed.Insert(index,(center,item.HalfWidth));
				Print(item.Text,center,item.Tint);
			}
		}
		void Actor(Vector3 pos,NpcDefinition npc)
		{
			if ( camera.WorldPosition.Distance(pos) > DebugDistance ) return;
			var screen = camera.BBoxToScreenPixels(new BBox(pos-1,pos+1),out bool visible).Center;
			if ( !visible ) return;
			string label = Show("npcs") || (npc.ObjectNpc && Show("entities")) ? $"N {Named(npc.Id,npc.Name)}" : "";
			if ( textures || colors || Show("models") || label.Length>0 ) Label(pos+Vector3.Up*12,label,npc.Models,null,npc);
		}
		if ( Debugging ) foreach ( var npc in Scene.GetAllComponents<RuneNpc>() )
			if ( mount.Npcs.TryGetValue(npc.DefinitionId,out var definition) )
				Actor(npc.WorldPosition+Vector3.Up*(npc.EyeHeight+10),definition);
		if ( Debugging )
		foreach ( var identity in Scene.GetAllComponents<CacheIdentity>() )
		{
			var pos = identity.WorldPosition+Vector3.Up*32;
			if ( identity.ObjectNpc && mount.Npcs.TryGetValue(identity.Id,out var objNpc) ) Actor(pos,objNpc);
			else if ( mount.Objects.TryGetValue(identity.Id,out var entry) )
			{
				string label = Show("entities") || Show("objects") ? $"E {Named(entry.Id,entry.Name)}" : "";
				if ( textures || colors || Show("models") || label.Length>0 ) Label(pos,label,entry.Models,entry);
			}
		}
		if ( !Debugging && !Input.MouseCursorVisible ) { Paint(); return; }
		var ray = camera.ScreenPixelToRay(Mouse.Position);
		var hit = Input.MouseCursorVisible ? Scene.Trace.Ray(ray,Math.Max(160,DebugDistance)).WithoutTags("trigger").Run() : default;
		float best = WorldTerrain.TileSize;
		int exact = -1;
		(int,int) region = default;
		if ( hit.Hit && hit.Triangle>=0 && picks.TryGetValue(hit.GameObject,out var pick) )
		{
			region = pick.Key;
			int index = Array.BinarySearch(pick.Ends,hit.Triangle+1);
			if ( index<0 ) index = ~index;
			if ( index<pick.Labels.Length ) exact = pick.Labels[index];
		}

		CatalogEntry selected = null;
		(int,int,int) tile = default;
		WorldAction pressed = hit.Hit ? hit.GameObject?.GetComponent<WorldAction>() : null;
		foreach ( var (key,items) in labels )
		{
			var origin = WorldTerrain.Origin(key.Item1,key.Item2);
			for ( int i=0; i<items.Count; i++ )
			{
				var item = items[i];
				bool pointed = exact==i && region==key;
				var pos = origin+item.Position;
				if ( !Debugging && item.Entry.Actions.Count==0 ) continue;
				if ( !pointed && camera.WorldPosition.Distance(pos) > Math.Max(160,DebugDistance) ) continue;
				string obj = $"O {Named(item.Entry.Id,item.Entry.Name)}";
				string label = Show("objects") || Show("entities") ? obj : "";
				if ( textures || colors || Show("models") || label.Length>0 ) Label(pos,label,item.Models,item.Entry);
				if ( pointed || exact<0 && hit.Hit && pos.Distance(hit.EndPosition) < best )
				{
					best = pos.Distance(hit.EndPosition);

					selected = item.Entry;
					tile = item.Tile;
				}
			}
		}
		if ( pressed.IsValid() )
		{
			selected = pressed.Entry;
			tile = pressed.Tile;

		}
		StackLabels();
		Paint();
		if ( selected == null ) return;
		if ( !Input.Pressed("attack2") || selected.Actions.Count == 0 ) return;
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault(p=>p.Active && !p.IsProxy);
		if ( !player.IsValid() || player.WorldPosition.Distance(hit.EndPosition)>160 ) return;
		var menu = new Sandbox.UI.Menu();
		foreach ( string option in selected.Actions.Distinct() )
		{
			string title = pressed.IsValid() ? pressed.Option(option) : option;
			menu.AddOption(title+" "+selected.Name,() =>
			{
				if ( pressed.IsValid() ) pressed.Act(player,title);
				else if ( player.IsValid() && player.WorldPosition.Distance(hit.EndPosition)<=160 ) Use(player,selected,tile,title);
			});
		}
		menu.Open();
	}
}

public sealed class WorldAction : Component, Component.IPressable
{
	internal CatalogEntry Entry;
	internal (int X,int Y,int Plane) Tile;
	RegionStream stream;
	Vector3 closed;
	Rotation rotation;
	int angle, shape, replacement;
	bool open, door, fence;
	int generation;
	Model original;

	internal void Setup(RegionStream owner,CatalogEntry entry,(int,int,int) tile,int direction,int type,
		bool isDoor,(int Replace,bool Fence,bool Metal) config)
	{
		stream = owner;
		Entry = entry;
		Tile = tile;
		angle = direction&3;
		shape = type;
		door = isDoor;
		fence = config.Fence;
		replacement = config.Replace;
		closed = WorldPosition;
		rotation = WorldRotation;
		original = GetComponent<ModelRenderer>()?.Model;
	}

	internal string Option(string action) => door && open && action == "Open" ? "Close" : action;
	string Default => door ? Option("Open") : Entry.Actions.FirstOrDefault() ?? "Enter";
	bool IPressable.CanPress(IPressable.Event e) => true;
	IPressable.Tooltip? IPressable.GetTooltip(IPressable.Event e) => new IPressable.Tooltip(Default,"door_front",Entry.Name);
	bool IPressable.Press(IPressable.Event e) => Act(e.Source.GameObject.Root.GetComponent<PlayerController>(),Default);

	internal bool Act(PlayerController player,string option)
	{
		if ( !player.IsValid() || player.WorldPosition.Distance(WorldPosition)>180 ) return false;
		if ( !door || option is not ("Open" or "Close") )
		{
			stream.Use(player,Entry,Tile,option);
			return true;
		}
		var second = Scene.GetAllComponents<WorldAction>().FirstOrDefault(p=>p!=this && p.door && p.Entry.Name==Entry.Name &&
			p.Tile.Plane==Tile.Plane && p.open==open && Math.Abs(p.Tile.X-Tile.X)+Math.Abs(p.Tile.Y-Tile.Y)==1);
		if ( open )
		{
			Close();
			second?.Close();
			return true;
		}
		int mod = shape==9 ? -1 : 1;
		Vector3 offset = WorldTerrain.TileSize*(angle switch
		{
			0 => Vector3.Right, 1 => Vector3.Backward, 2 => Vector3.Left, _ => Vector3.Forward
		});
		int first = (angle+mod+4)%4;
		if ( second == null )
		{
			if ( replacement==4577 )
			{
				replacement = 4578;
				Open(closed+offset*mod+Vector3.Backward*WorldTerrain.TileSize,3);
				replacement = 4577;
			}
			else Open(closed+offset*mod,first);
			return true;
		}
		bool lower = second.Tile.X<Tile.X || second.Tile.Y<Tile.Y;
		if ( fence )
		{
			var start = (lower ? second.closed : closed)+offset;
			int dir = (angle+(angle>=2 ? 1 : 3))%4;
			Open(start,dir);
			second.Open(start+offset,dir);
			return true;
		}
		int side = second.Tile.X<Tile.X ? 0 : second.Tile.Y>Tile.Y ? 1 : second.Tile.X>Tile.X ? 2 : 3;
		if ( first == side ) first = (first+2)%4;
		Open(closed+offset*mod,first);
		second.Open(second.closed+offset,(first+2)%4);
		return true;
	}

	void Open(Vector3 position,int direction)
	{
		open = true;
		_ = AutoClose(++generation);
		WorldPosition = position;
		WorldRotation = Rotation.FromYaw(-90*direction);
		if ( replacement > 0 && Sandbox.Mounting.Directory.Get("2009scape") is RuneScapeMount mount &&
			mount.Objects.TryGetValue(replacement,out var other) && other.Models.Length>0 )
		{
			string path = $"mount://2009scape/{other.Model}";
			var model = mount.GetByPath(path) != null ? Model.Load(path) : null;
			if ( model.IsValid() && !model.IsError && GetComponent<ModelRenderer>() is { } renderer ) renderer.Model = model;
		}
	}

	void Close()
	{
		open = false;
		WorldPosition = closed;
		WorldRotation = rotation;
		if ( original.IsValid() && GetComponent<ModelRenderer>() is { } renderer ) renderer.Model = original;
	}

	async Task AutoClose(int opened)
	{
		await GameTask.DelaySeconds(500*0.6f);
		if ( this.IsValid() && open && opened==generation ) Close();
	}
}
