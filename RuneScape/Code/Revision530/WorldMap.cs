using Sandbox.Rendering;
namespace RuneScape;

internal sealed class WorldMap( string name,int tileX,int tileY ) : SceneLoader<RuneScapeMount>
{
	internal static readonly Dictionary<string,(int X,int Y)> Places = new(StringComparer.OrdinalIgnoreCase)
	{
		// ModernListeners, TeleotherSpells and worldprops/default.conf.
		["Lumbridge"] = (3221,3219),
		["Varrock"] = (3213,3424), ["GrandExchange"] = (3165,3472), ["Falador"] = (2965,3378),
		["Camelot"] = (2758,3478), ["SeersVillage"] = (2725,3485), ["Ardougne"] = (2662,3307),
		["Watchtower"] = (2549,3112), ["Trollheim"] = (2891,3678), ["ApeAtoll"] = (2795,2798),
		// AncientTeleportPlugin.
		["Edgeville"] = (3087,3495), ["Paddewwa"] = (3098,9882), ["Senntisten"] = (3320,3338),
		["Kharyrll"] = (3493,3472), ["Lassar"] = (3003,3470), ["Dareeyak"] = (2966,3696),
		["Carrallangar"] = (3217,3676), ["Annakarl"] = (3287,3883), ["Ghorrock"] = (2972,3873),
		// LunarListeners. Group spells share the solo destinations.
		["LunarHome"] = (2100,3914), ["Moonclan"] = (2111,3916), ["Ourania"] = (2469,3247),
		["Waterbirth"] = (2527,3739), ["BarbarianOutpost"] = (2544,3572), ["PortKhazard"] = (2656,3157),
		["FishingGuild"] = (2611,3393), ["Catherby"] = (2804,3433), ["IcePlateau"] = (2972,3873),
		// HouseLocation exterior portals and EnchantedJewellery glory locations.
		["Rimmington"] = (2953,3224), ["Taverley"] = (2893,3465), ["Pollnivneach"] = (3340,3003),
		["Rellekka"] = (2670,3631), ["Brimhaven"] = (2757,3178), ["Yanille"] = (2544,3096),
		["Draynor"] = (3104,3249), ["AlKharid"] = (3292,3175), ["Karamja"] = (2919,3175)
	};

	internal static string Title(string name) => string.Concat(name.Select((c,i) => i > 0 && char.IsUpper(c) ? $" {c}" : c.ToString()));

	internal static int Plane( string place ) => place.Replace(" ","").Equals("ApeAtoll",StringComparison.OrdinalIgnoreCase) ? 1 : 0;

	protected override Texture GetThumbnail() => Host.Atlas.Preview(tileX,tileY);

	protected override void BuildScene()
	{
		var root = new GameObject( true,"2009Scape" );
		var stream = root.AddComponent<RegionStream>();
		stream.StartX = tileX>>6;
		stream.StartY = tileY>>6;
		var start = RegionData.Read( Host.Maps,tileX>>6,tileY>>6,Host.RegionKeys );
		stream.Seed(start);
		var spawn = new GameObject( root,true,name );
		spawn.LocalPosition = WorldTerrain.Local(tileX-3231.5f,tileY-3231.5f,start.Tiles[Plane(name),tileX&63,tileY&63].Height) + Vector3.Up*8;
		spawn.AddComponent<SpawnPoint>();
	}
}

public sealed partial class RegionStream : Component, Component.ExecuteInEditor, Component.IDamageable.IEvents
{
	RuneScapeMount mount;
	Cache530 reader;
	readonly Dictionary<(int,int),RegionData> regions = new();
	readonly Dictionary<(int,int),GameObject> loaded = new();
	[Property] public int StartX { get; set; } = 50;
	[Property] public int StartY { get; set; } = 50;
	readonly Dictionary<(int,int),Task<RegionData>> reading = new();
	readonly Dictionary<(int,int),Task<Prepared>> building = new();
	readonly Dictionary<(int,int),List<(Vector3 Position,CatalogEntry Entry,int[] Models,(int X,int Y,int Plane) Tile)>> labels = new();
	readonly Dictionary<GameObject,((int,int) Key,int[] Ends,int[] Labels)> picks = new();

	void Forget((int,int) key)
	{
		labels.Remove(key);
		if ( key==FishingRegion ) fishingSpots.Clear();
		foreach ( var go in picks.Where(pair=>pair.Value.Key==key).Select(pair=>pair.Key).ToArray() )
			picks.Remove(go);
	}
	readonly HashSet<(int,int)> wanted = new();
	readonly Dictionary<Placement,GameObject> actors = new();
	readonly Queue<(GameObject Parent,Placement Spawn,Vector3 Position)> pending = new();
	(int,int)? environment;
	DirectionalLight sun;
	AmbientLight ambient;
	Fog fog;
	SkyBox2D sky;
	Material horizon;
	TimeUntil refresh;

	internal void Seed( RegionData start ) => regions[(StartX,StartY)] = start;

	protected override void OnStart()
	{
		mount = Sandbox.Mounting.Directory.Get( "2009scape" ) as RuneScapeMount;
		if ( mount == null || !mount.IsMounted ) { Enabled = false; return; }
		reader = mount.Maps;
		if ( !Scene.IsEditor )
		{
			var current = Scene.PhysicsWorld.CollisionRules;
			var rules = new Sandbox.Physics.CollisionRules { Defaults = new(current.Defaults), Pairs = new(current.Pairs) };
			rules.Pairs[("rs_passable","player")] = Sandbox.Physics.CollisionRules.Result.Ignore;
			rules.Pairs[("rs_passable","playercontroller")] = Sandbox.Physics.CollisionRules.Result.Ignore;
			rules.Clean();
			Scene.PhysicsWorld.SetCollisionRules(rules);
			GameObject.AddComponent<RegionMusic>().Initialize(mount);
		}
		var lighting = new GameObject( GameObject,true,"RT4 environment" );
		if ( Scene.IsEditor ) lighting.Flags |= GameObjectFlags.NotSaved;
		sun = lighting.AddComponent<DirectionalLight>();
		sun.Shadows = true;
		ambient = lighting.AddComponent<AmbientLight>();
		fog = lighting.AddComponent<Fog>();
		sky = lighting.AddComponent<SkyBox2D>();
		sky.SkyIndirectLighting = false;
		horizon = Material.Create( "2009scape/horizon.vmat","shaders/2009scape/sky.shader" );
		sky.SkyMaterial = horizon;
		UpdateRegions();
		Pump();
	}

	internal static (int,int) Region( Vector3 position ) =>
		((int)MathF.Floor((3232+position.y/WorldTerrain.TileSize)/64),
		 (int)MathF.Floor((3232-position.x/WorldTerrain.TileSize)/64));

	void UpdateRegions()
	{
		refresh = 0.25f;
		wanted.Clear();
		var focus = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : WorldPosition;
		var center = environment == null || (Scene.IsEditor && !Scene.Camera.IsValid()) ? (StartX,StartY) : Region(focus);
		void Include( (int x,int y) key )
		{
			wanted.Add(key);
			for ( int x = key.x-1; x <= key.x+1; x++ )
			for ( int y = key.y-1; y <= key.y+1; y++ ) wanted.Add((x,y));
		}
		Include(center);
		foreach ( var dest in travel.Values ) Include((dest.X>>6,dest.Y>>6));
		if ( Networking.IsHost )
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				if ( player.Active ) Include(Region(player.WorldPosition));
		foreach ( var key in loaded.Keys )
		{
			if ( wanted.Contains(key) ) continue;
			loaded[key]?.Destroy();
			loaded.Remove(key);
			Forget(key);
		}
		foreach ( var key in regions.Keys.Where( k => !wanted.Any( w => Math.Abs(k.Item1-w.Item1)<=1 && Math.Abs(k.Item2-w.Item2)<=1 ) ).ToArray() )
			regions.Remove(key);
		foreach ( var (spawn,actor) in actors )
		{
			if ( wanted.Contains((spawn.X>>6,spawn.Y>>6)) ) continue;
			if ( actor.IsValid() && wanted.Contains(Region(actor.WorldPosition)) ) continue;
			if ( actor.IsValid() ) actor.Destroy();
			actors.Remove(spawn);
		}
		if ( environment != center && regions.GetValueOrDefault(center) is { } data )
		{
			waterDirty = true;
			environment = center;
			var tint = Rgb(data.Sun);
			sun.WorldRotation = Rotation.LookAt( -data.Direction.Normal );
			sun.LightColor = tint*data.Diffuse;
			ambient.Color = tint*data.Ambient;
			fog.Color = Rgb(data.Fog);
			// RT4 GlobalConfig defaults to 56 tiles and 512 units of fade.
			fog.FogEnabled = fog.DistanceEnabled = true;
			fog.Mode = FogMode.Distance;
			fog.DistanceMetric = FogDistanceMetric.Radial;
			fog.DistanceRange = new Vector2(Math.Max(50,6144-data.Depth),6656)*WorldTerrain.Unit;
			fog.MaximumOpacity = fog.FalloffExponent = 1;
			Scene.RenderAttributes.Set("RSFogRange",fog.DistanceRange);
			fog.HeightEnabled = fog.SunLightingEnabled = false;
			fog.ColorSource = FogColorSource.Constant;
			horizon.Set( "g_vHorizon", new Vector3(fog.Color.r,fog.Color.g,fog.Color.b) );
		}
		if ( Scene.Camera.IsValid() && environment.HasValue && Scene.Camera.BackgroundColor != fog.Color ) Scene.Camera.BackgroundColor = fog.Color;
	}

	static Color Rgb( int value ) => new( (value>>16&255)/255f,(value>>8&255)/255f,(value&255)/255f );

	bool waterDirty = true;
	Texture waterField;
	const int FieldSize = 192;
	readonly byte[] waterPixels = new byte[FieldSize*FieldSize*16];

	void UpdateWaterField()
	{
		if ( !waterDirty || environment is not { } center ) return;
		waterDirty = false;
		Array.Clear(waterPixels);
		int left = center.Item1-1, bottom = center.Item2-1;
		for ( int a=0; a<3; a++ )
		for ( int b=0; b<3; b++ )
		{
			if ( regions.GetValueOrDefault((left+a,bottom+b)) is not { } area ) continue;
			var terrain = new WorldTerrain(mount,regions,left+a,bottom+b);
			for ( int x=0; x<64; x++ )
			for ( int y=0; y<64; y++ )
			{
				var tile = area.Tiles[0,x,y];
				if ( !Water(tile) ) continue;
				var pixel = waterPixels.AsSpan(((b*64+y)*FieldSize+a*64+x)*16,16);
				float level = terrain.WaterLevel(x,y);
				if ( area.Bed!=null && terrain.Height(x,y,-1)>=level && terrain.Height(x+1,y,-1)>=level &&
					terrain.Height(x,y+1,-1)>=level && terrain.Height(x+1,y+1,-1)>=level ) continue;
				BitConverter.TryWriteBytes(pixel,level*WorldTerrain.Unit);
				// Include sloping beds even when the southwest corner is dry.
				float bed = area.Bed == null ? tile.Height-512 : Math.Min(
					Math.Min(terrain.Height(x,y,-1),terrain.Height(x+1,y,-1)),
					Math.Min(terrain.Height(x,y+1,-1),terrain.Height(x+1,y+1,-1)));
				BitConverter.TryWriteBytes(pixel[4..],bed*WorldTerrain.Unit);
				BitConverter.TryWriteBytes(pixel[8..],(float)mount.Floors.Over[tile.Overlay].WaterColor);
				BitConverter.TryWriteBytes(pixel[12..],1f);
			}
		}
		if ( waterField == null )
			waterField = Texture.Create(FieldSize,FieldSize,ImageFormat.RGBA32323232F).WithData(waterPixels).Finish();
		else waterField.Update(waterPixels);
		Scene.RenderAttributes.Set("RSWaterField",waterField);
		Scene.RenderAttributes.Set("RSWaterGrid",new Vector4(3232-left*64,3232-bottom*64,1/WorldTerrain.TileSize,FieldSize));
	}

	protected override void OnPreRender()
	{
		if ( !Scene.IsEditor && reader != null && !Application.IsHeadless ) DrawLabels();
	}

	bool? lastInterpolation;
	static readonly Sandbox.Diagnostics.ProfileScope streaming = new("RS streaming");

	protected override void OnUpdate()
	{
		if ( reader == null ) return;
		using var profile = streaming.Start();
		if ( lastInterpolation!=CacheModel.Interpolate )
		{
			lastInterpolation = CacheModel.Interpolate;
			Scene.RenderAttributes.Set("RSInterpolate",CacheModel.Interpolate ? 1f : 0f);
		}
		if ( refresh ) UpdateRegions();
		if ( fishingSpots.Count!=0 && nextSpotCheck ) UpdateFishingSpots();
		if ( integration != null || reading.Count != 0 || building.Count != 0 || wanted.Count != loaded.Count ) Pump();
		if ( travel.Count != 0 ) UpdateTravel();
		if ( waterDirty && !Application.IsHeadless && Scene.Camera.IsValid() ) UpdateWaterField();

		for ( int i = 0; i < 2 && pending.Count != 0; i++ )
		{
			var (parent,spawn,position) = pending.Dequeue();
			if ( actors.ContainsKey(spawn) || !parent.IsValid() || !mount.Npcs.TryGetValue(spawn.Id,out var npc) ) continue;
			string path = npc.ObjectNpc ? $"entities/object_npcs/npc_{npc.Prefab}" : $"entities/npcs/npc_{npc.Prefab}";
			string prefab = $"mount://2009scape/{path}.prefab";
			if ( mount.GetByPath(prefab) == null || PrefabFile.Load(prefab) == null ) continue;
			// Bridge tiles can have an invisible upper floor whose actual walking
			// surface is a scenery mesh (for example the Grand Exchange platform).
			var above = position+Vector3.Up*12;
			var below = position-Vector3.Up*16;
			var groundHit = Scene.Trace.Ray(above,below).WithTag("rs_ground").Run();
			var platform = Scene.Trace.Ray(above,below).WithTag("rs_platform").Run();
			if ( platform.Hit && platform.Normal.z >= 0.6f && (!groundHit.Hit ||
				Math.Abs(platform.EndPosition.z-position.z) < Math.Abs(groundHit.EndPosition.z-position.z)) )
				groundHit = platform;
			if ( npc.Name == "Fishing spot" && WaterAt(position) is float surface ) position = position.WithZ(surface);
			else if ( groundHit.Hit ) position = groundHit.EndPosition;
			else if ( npc.Name is not ("Duck" or "Duckling" or "Drake" or "Swan") ) continue;
			if ( !npc.ObjectNpc && npc.Name is not ("Duck" or "Duckling" or "Drake" or "Swan") )
			{
				var model = Model.Load($"mount://2009scape/{npc.Model}");
				if ( !model.IsValid() || model.IsError ) continue;
				var size = model.Bounds.Size;
				float radius = npc.GoblinRig ? 12*RuneNpc.Size : Math.Clamp(Math.Min(size.x,size.y)*0.35f,4,128);
				float height = npc.GoblinRig ? 48*RuneNpc.Size : Math.Clamp(size.z,8,512);
				if ( !Landing(ref position,radius,height) ) continue;
			}
			var actor = GameObject.Clone( prefab,new CloneConfig(new Transform(position)) );
			if ( !actor.IsValid() ) continue;
			if ( npc.ObjectNpc && actor.GetComponent<Rigidbody>() is { } body ) body.MotionEnabled = false;
			int facing = spawn.Facing;
			if ( facing is >= 0 and < 8 )
			{
				int[] yaw = [-135,180,135,-90,90,-45,0,45];
				actor.WorldRotation = Rotation.FromYaw(yaw[facing]);
			}
			if ( actor.GetComponent<RuneNpc>() is { } ai && !spawn.Mobile )
			{
				ai.Mobile = false;
				ai.Mover.MotionEnabled = false;
			}
			if ( Networking.IsActive ) actor.NetworkSpawn();
			actors[spawn] = actor;
		}
	}

	bool Landing(ref Vector3 pos,float radius,float height)
	{
		for ( int ring=0; ring<=2; ring++ )
		for ( int step=0; step<(ring==0 ? 1 : 8); step++ )
		{
			var test = pos+Rotation.FromYaw(45*step).Forward*(ring*WorldTerrain.TileSize);
			var floor = Scene.Trace.Ray(test+Vector3.Up*12,test-Vector3.Up*24).WithAnyTags("rs_ground","rs_platform").Run();
			if ( !floor.Hit || floor.Normal.z<0.65f ) continue;
			var feet = floor.EndPosition;
			if ( WaterAt(feet) is float level && level>feet.z ) continue;
			var box = new BBox(new Vector3(-radius,-radius,0),new Vector3(radius,radius,height-2));
			var check = Scene.Trace.Ray(feet+Vector3.Up*2,feet+Vector3.Up).Size(box).WithoutTags("trigger","rs_ground").Run();
			if ( check.Hit || check.StartedSolid ) continue;
			pos = feet;
			return true;
		}
		return false;
	}

	readonly record struct Part(HdBatch Batch,int[] Ids,BBox Bounds);
	// Completed source batches are immutable. Placements transform copies only.
	readonly Dictionary<(int,int,bool),Part> sharedParts = new();
	readonly Queue<(int,int,bool)> age = new();
	int cachedVertices;

	Part Source(Cache530 reader,CatalogEntry obj,int model,bool wall)
	{
		var key = (obj.Id,model,wall);
		lock ( sharedParts )
			if ( sharedParts.TryGetValue(key,out var cached) ) return cached;
		var part = model < 0 ? obj : new CatalogEntry(obj.Id) { Models = [model], Colors = obj.Colors, Textures = obj.Textures,
			Scale = obj.Scale,Offset = obj.Offset,Mirror = obj.Mirror };
		var rig = new CacheRig(reader,null,part);
		rig.Read(0);
		var batch = CacheModel.MakeMesh(rig,mount.Floors,wall);
		var result = new Part(batch,model >= 0 ? [model] : obj.Models,rig.Positions.Count>0 ? BBox.FromPoints(rig.Positions) : default);
		lock ( sharedParts )
		{
			if ( sharedParts.TryGetValue(key,out var cached) ) return cached;
			sharedParts.Add(key,result);
			age.Enqueue(key);
			cachedVertices += batch.VertexCount;
			while ( cachedVertices>400000 || age.Count>2048 )
			{
				var old = age.Dequeue();
				cachedVertices -= sharedParts[old].Batch.VertexCount;
				sharedParts.Remove(old);
			}
		}
		return result;
	}

	sealed class Prepared
	{
		public readonly HdBatch Ground = new(), Liquid = new(), Scenery = new(), Decor = new();
		public readonly List<(Vector3 Position,CatalogEntry Entry,int[] Models,(int X,int Y,int Plane) Tile)> Labels = new();
		public readonly List<(CatalogEntry Entry,Vector3 Origin)> Sounds = new();
		public readonly List<(CatalogEntry Entry,Vector3 Origin,Rotation Rotation,HdBatch Mesh,(int X,int Y,int Plane) Tile,int Angle,int Shape,CacheRig Contoured)> Dynamic = new();
	}

	IEnumerator<int> integration;
	(int,int) integrating;
	GameObject partialRoot;

	void Pump()
	{
		foreach ( var (key,task) in reading )
		{
			if ( !task.IsCompleted ) continue;
			reading.Remove(key);
			if ( task.IsFaulted ) Log.Warning($"Region {key}: {task.Exception.GetBaseException().Message}");
			waterDirty = true;
			regions[key] = task.IsCompletedSuccessfully ? task.Result : null;
		}
		if ( integration != null )
		{
			if ( !wanted.Contains(integrating) )
			{
				partialRoot?.Destroy();
				Forget(integrating);
				integration.Dispose();
				integration = null;
			}
			else
			{
				long begin = System.Diagnostics.Stopwatch.GetTimestamp();
				double budget = Math.Clamp(4.0-Time.Delta*120,0.5,3);
				do
				{
					if ( integration.MoveNext() ) continue;
					integration.Dispose();
					integration = null;
					break;
				} while ( System.Diagnostics.Stopwatch.GetElapsedTime(begin).TotalMilliseconds < budget );
			}
			if ( integration == null ) partialRoot = null;
		}
		if ( integration == null )
		foreach ( var (key,task) in building )
		{
			if ( !task.IsCompleted ) continue;
			building.Remove(key);
			if ( !wanted.Contains(key) ) continue;
			if ( task.IsFaulted ) Log.Warning($"Mesh {key}: {task.Exception.GetBaseException().Message}");
			if ( task.IsCompletedSuccessfully ) { integrating = key; integration = Load(key.Item1,key.Item2,task.Result); }
			else loaded[key] = null;
			break;
		}
		foreach ( var (x,y) in wanted )
		{
			if ( (integration != null && integrating == (x,y)) || loaded.ContainsKey((x,y)) || building.ContainsKey((x,y)) ) continue;
			bool ready = true;
			for ( int a = x-1; a <= x+1; a++ )
			for ( int b = y-1; b <= y+1; b++ )
			{
				var key = (a,b);
				if ( regions.ContainsKey(key) ) continue;
				ready = false;
				if ( reading.Count < 4 && !reading.ContainsKey(key) )
					reading[key] = GameTask.RunInThreadAsync( () => RegionData.Read(reader,key.a,key.b,mount.RegionKeys) );
			}
			if ( !ready || building.Count >= 3 ) continue;
			if ( regions[(x,y)] == null ) { loaded[(x,y)] = null; continue; }
			var snapshot = new Dictionary<(int,int),RegionData>(regions);
			building[(x,y)] = GameTask.RunInThreadAsync( () => Prepare(x,y,snapshot) );
		}
	}

	Prepared Prepare( int x,int y,Dictionary<(int,int),RegionData> snapshot )
	{
		using var profile = Sandbox.Diagnostics.ProfileScope.Open("RS prepare");
		var reader = mount.Reader();
		var parts = new Dictionary<(int,int,bool),Part>();
		var area = snapshot[(x,y)];
		var terrain = new WorldTerrain(mount,snapshot,x,y);
		var result = new Prepared();
		for ( int plane = area.Bed == null ? 0 : -1; plane < 4; plane++ ) terrain.Ground(result.Ground,result.Liquid,plane);
		var scenery = result.Scenery;
		var decor = result.Decor;
		var walls = new Dictionary<(int,int,int),int>();
		foreach ( var loc in area.Locations )
			if ( loc.Shape is 0 or 2 && mount.Objects.TryGetValue(loc.Id,out var wallType) )
				walls[(loc.X,loc.Y,loc.Plane)] = wallType.WallOffset;
		foreach ( var loc in area.Locations )
		{
			if ( !mount.Objects.TryGetValue(loc.Id,out var obj) || loc.Plane >= 4 ) continue;
			int shape = loc.Shape switch { 11 => 10, >=5 and <=8 => 4, _ => loc.Shape };
			int model = obj.Shapes?.GetValueOrDefault(shape,-1) ?? -1;
			if ( obj.Shapes != null && model < 0 ) continue;
			float u = loc.X + ((loc.Angle&1)==0 ? obj.Width : obj.Length)*0.5f;
			float v = loc.Y + ((loc.Angle&1)==0 ? obj.Length : obj.Width)*0.5f;
			float h = terrain.Height(u,v,loc.Plane);
			var origin = WorldTerrain.Local(u,v,h);
			if ( obj.Sound >= 0 || obj.RandomSounds.Length > 0 )
				result.Sounds.Add((obj,origin));
			if ( model < 0 && obj.Models.Length == 0 ) continue;
			bool animate = obj.Animation is >= 0 and < 65535 && obj.Models.Length > 0;
			var tile = (x*64+loc.X,y*64+loc.Y,loc.Plane);
			bool interact = IsDoor(obj) || Portals.ContainsKey(obj.Id) || Special.ContainsKey(tile) ||
				obj.Actions.Any(TravelAction) || obj.Id == 18493;
			bool wall = loc.Shape is 0 or 1 or 2 or 3 or 9;
			if ( !parts.TryGetValue((obj.Id,model,wall),out var cached) )
			{
				parts[(obj.Id,model,wall)] = cached = Source(reader,obj,model,wall);
			}
			var mesh = cached.Batch;
			// Scenery bases within one terrain height step of a flat floor can
			// otherwise disappear under the floor, including recessed basin water.
			float low = cached.Bounds.Mins.z;
			if ( shape==10 && !obj.Contour && obj.Offset.z==0 && low<0 && low>=-8*WorldTerrain.Unit &&
				cached.Bounds.Maxs.z>0 && terrain.Height(u-0.5f,v-0.5f,loc.Plane)==h &&
				terrain.Height(u+0.5f,v-0.5f,loc.Plane)==h && terrain.Height(u-0.5f,v+0.5f,loc.Plane)==h &&
				terrain.Height(u+0.5f,v+0.5f,loc.Plane)==h )
				origin.z -= low;

			float Contour(Vector3 pos)
			{
				float a = pos.y/WorldTerrain.TileSize, b = -pos.x/WorldTerrain.TileSize;
				float floor = terrain.Height(a,b,loc.Plane);
				float delta = (floor-h)*WorldTerrain.Unit;
				float z = pos.z-origin.z;
				if ( obj.ContourType==2 )
				{
					float limit = cached.Bounds.Maxs.z*obj.ContourAmount/65536f;
					return limit>0 ? delta*Math.Max(0,1-z/limit) : 0;
				}
				if ( obj.ContourType is 4 or 5 )
				{
					if ( loc.Plane>=3 ) return 0;
					float above = terrain.Height(a,b,loc.Plane+1);
					float height = cached.Bounds.Size.z;
					if ( obj.ContourType==4 ) return (above-h)*WorldTerrain.Unit-height;
					return height>0 ? delta+z*((above-floor)*WorldTerrain.Unit/height-1) : delta;
				}
				return delta;
			}
			bool solid = loc.Shape switch
			{
				22 => obj.BlockWalk == 1,
				>=4 and <=8 => false,
				_ => obj.BlockWalk != 0
			};
			void Place( int angle, bool mirror )
			{
				var rot = Rotation.FromYaw(-90*angle-(loc.Shape is 6 or 7 or 8 or 11 ? 45 : 0));
				// LocType translates after rotation. CacheRig includes this offset for inventory models.
				var offset = obj.Offset*WorldTerrain.Unit;
				var placed = origin+offset-rot*offset;
				// The cache puts wall decals exactly on the tile boundary. Move
				// only that coincident plane inward by a fraction of a cache unit.
				if ( shape==4 && Math.Abs(cached.Bounds.Mins.y+WorldTerrain.TileSize*0.5f)<0.001f )
					placed += rot*Vector3.Left*(WorldTerrain.Unit*0.25f);
				if ( shape==22 && cached.Bounds.Size.z<0.001f && Math.Abs(low)<0.001f )
					placed.z += WorldTerrain.Unit*0.25f;
				if ( loc.Shape is 6 or 7 or 8 )
					placed += Rotation.FromYaw(-90*angle)*new Vector3(45,45,0)*WorldTerrain.Unit;
				if ( loc.Shape is 5 or 6 or 8 )
				{
					bool diagonal = loc.Shape != 5;
					float distance = walls.GetValueOrDefault((loc.X,loc.Y,loc.Plane),16)*WorldTerrain.Unit;
					placed += Rotation.FromYaw(-90*loc.Angle) * (diagonal ? new Vector3(1,1,0)*0.5f : Vector3.Left) * distance;
				}
				if ( obj.ContourType==3 )
				{
					float dx=(obj.ContourAmount&255)/64f,dy=(obj.ContourAmount>>8)/64f;
					float sw=terrain.Height(u-dx,v-dy,loc.Plane),se=terrain.Height(u+dx,v-dy,loc.Plane);
					float nw=terrain.Height(u-dx,v+dy,loc.Plane),ne=terrain.Height(u+dx,v+dy,loc.Plane);
					var normal=new Vector3(dy>0 ? (Math.Min(nw,ne)-Math.Min(sw,se))/(256*dy) : 0,
						dx>0 ? (Math.Min(sw,nw)-Math.Min(se,ne))/(256*dx) : 0,1).Normal;
					rot = Rotation.FromToRotation(Vector3.Up,normal)*rot;
					placed.z += (Math.Min(sw+ne,se+nw)*0.5f-h)*WorldTerrain.Unit;
				}
				var center = cached.Bounds.Center;
				if ( mirror ) center.x *= -1;
				center = placed + rot*center;
				if ( obj.Contour && obj.ContourType!=3 ) center.z += Contour(center);
				result.Labels.Add((center,obj,cached.Ids,tile));
				if ( (animate || interact) && !mirror )
				{
					var local = new HdBatch();
					// Contour in world tile coordinates, but keep the mesh local for the
					// renderer and collider. Flat placements still share the cached model.
					bool changed = false;
					float LocalContour(Vector3 point)
					{
						float dz = Contour(placed+rot*point);
						changed |= Math.Abs(dz)>0.0001f;
						return dz;
					}
					local.Place(mesh,Vector3.Zero,Rotation.Identity,solid || interact,false,
						obj.Contour && obj.ContourType!=3 ? LocalContour : null,mount.Doors.GetValueOrDefault(obj.Id).Metal ? (byte)2 : SurfaceFor(obj));
					CacheRig bent = null;
					if ( animate && changed )
					{
						bent = new CacheRig(reader,null,model<0 ? obj : obj.Variant(model));
						bent.Read(0);
						for ( int k=0; k<bent.Positions.Count; k++ )
							bent.Positions[k] += Vector3.Up*LocalContour(bent.Positions[k]);
					}
					result.Dynamic.Add((obj,placed,rot,local,tile,angle,loc.Shape,bent));
				}
				else
				{
					var batch = obj.Shadow ? scenery : decor;
					bool panel = mesh.CeilingPanel(out float height);
					bool covered = panel && loc.Plane<3 && terrain.HasFloor(loc.X,loc.Y,loc.Plane+1,placed.z+height,obj.Contour);
					batch.Place(mesh,placed,rot,solid,mirror,obj.Contour && obj.ContourType!=3 ? Contour : null,SurfaceFor(obj),covered:covered,ceiling:panel,plane:wall || shape is >=12 and <=21 ? loc.Plane : -1);
					batch.RecordPlacement(result.Labels.Count-1);
				}
			}
			Place(loc.Angle+(loc.Shape == 7 ? 2 : 0),loc.Shape==2);
			if ( loc.Shape is 2 or 8 ) Place(loc.Angle+(loc.Shape==2 ? 1 : 2),false);
		}
		var textureIds = result.Ground.TextureIds().Concat(result.Liquid.TextureIds()).Concat(scenery.TextureIds()).Concat(decor.TextureIds())
			.Concat(result.Dynamic.SelectMany(item => item.Mesh.TextureIds()));
		mount.Materials.Prepare(reader,textureIds);
		result.Ground.PrepareBuffers(mount.Materials);
		result.Liquid.PrepareBuffers(mount.Materials);
		scenery.PrepareBuffers(mount.Materials);
		decor.PrepareBuffers(mount.Materials);
		result.Ground.Cook();
		result.Liquid.Cook();
		scenery.Cook();
		decor.Cook();
		foreach ( var item in result.Dynamic ) item.Mesh.Cook();
		return result;
	}

	IEnumerator<int> Load( int x,int y,Prepared data )
	{
		var area = regions[(x,y)];
		var terrain = new WorldTerrain(mount,regions,x,y);
		var root = partialRoot = new GameObject( GameObject,true,$"Region {x} {y}" );
		if ( Scene.IsEditor ) root.Flags |= GameObjectFlags.NotSaved;
		root.LocalPosition = WorldTerrain.Origin(x,y);
		labels[(x,y)] = data.Labels;
		foreach ( int step in Upload(root,data.Ground,"Ground",true) ) yield return step;
		yield return 0;
		foreach ( int step in Upload(root,data.Scenery,"Scenery",true) ) yield return step;
		yield return 0;
		foreach ( int step in Upload(root,data.Decor,"Non-shadow scenery",false) ) yield return step;
		yield return 0;
		foreach ( int step in Upload(root,data.Liquid,"Water surface",false) ) yield return step;
		AddWater(root,area,x,y);
		if ( !Scene.IsEditor )
		foreach ( var (obj,origin) in data.Sounds )
		{
			var sound = new GameObject(root,true,"Area sound");
			sound.LocalPosition = origin;
			sound.AddComponent<AreaSound>().Source = obj;
		}
		int count = 0;
		foreach ( var (obj,origin,rotation,mesh,tile,angle,shape,bent) in data.Dynamic )
		{
			if ( ++count % 8 == 0 ) yield return 0;
			var go = new GameObject(root,true,obj.Title);
			go.LocalPosition = origin;
			go.LocalRotation = rotation;
			bool animated = obj.Animation is >= 0 and < 65535 && obj.Models.Length > 0;
			string path = $"mount://2009scape/{obj.PlacedModel(shape is >=5 and <=8 ? 4 : shape == 11 ? 10 : shape)}";
			var model = bent!=null ? CacheModel.Build(mount,path,bent,obj.Id,placed:true) :
				animated && mount.GetByPath(path) != null ? Model.Load(path) : null;
			if ( model.IsValid() && !model.IsError )
			{
				var renderer = go.AddComponent<SkinnedModelRenderer>();
				renderer.Model = model;
				renderer.UseAnimGraph = false;
				renderer.Sequence.Name = "idle";
				renderer.Sequence.Looping = true;
				mesh.AttachContacts(go);
				if ( mesh.CollisionModel != null ) go.AddComponent<ModelCollider>().Model = mesh.CollisionModel;
			}
			else Build(go,mesh,obj.Title,obj.Shadow,attach:true);
			if ( IsDoor(obj) || obj.Actions.Count > 0 || Portals.ContainsKey(obj.Id) || Special.ContainsKey(tile) )
				go.AddComponent<WorldAction>().Setup(this,obj,tile,angle,shape,IsDoor(obj),mount.Doors.GetValueOrDefault(obj.Id));
		}
		loaded[(x,y)] = root;
		foreach ( var light in area.Lights )
		{
			if ( light.Plane >= 4 || light.X >= 8192 || light.Y >= 8192 ) continue;
			var go = new GameObject(root,true,"RT4 light");
			go.LocalPosition = WorldTerrain.Local(light.X/128f,light.Y/128f,area.Tiles[light.Plane,light.X>>7,light.Y>>7].Height+light.Z);
			var point = go.AddComponent<PointLight>();
			point.Radius = (light.Radius+0.5f)*WorldTerrain.TileSize;
			point.Shadows = false;
			point.LightColor = new Color(CacheModel.Channel(light.Color,1.0/3)/255f,CacheModel.Channel(light.Color,0)/255f,CacheModel.Channel(light.Color,-1.0/3)/255f);
			if ( (light.Preset&31) is >=2 and <=16 ) go.AddComponent<LightCycle>().Setup(point,light.Preset);
		}
		if ( Scene.IsEditor ) yield break;
		if ( Networking.IsHost && (x,y)==FishingRegion ) StartFishingSpots(root);
		if ( Networking.IsHost && mount.Spawns.TryGetValue((x,y),out var npcs) )
		foreach ( var spawn in npcs )
		{
			if ( (uint)spawn.Plane >= 4 ) continue;
			float u = (spawn.X&63)+0.5f, v = (spawn.Y&63)+0.5f;
			int p = spawn.Plane;
			if ( p < 3 && (area.Tiles[1,spawn.X&63,spawn.Y&63].Flags&2)!=0 ) p++;
			pending.Enqueue( (root,spawn,root.WorldPosition+WorldTerrain.Local(u,v,terrain.Height(u,v,p))) );
		}
	}

	IEnumerable<int> Upload( GameObject parent,HdBatch batch,string name,bool shadow )
	{
		if ( !batch.HasBuffers ) yield break;
		var builder = Model.Builder.WithName($"{parent.Name} {name}");
		foreach ( int step in batch.Upload(builder,mount.Materials) ) yield return step;
		Attach(parent,batch,name,shadow,false,builder.Create());
	}

	void Build( GameObject parent,HdBatch batch,string name,bool shadow,bool attach = false )
	{
		var builder = Model.Builder.WithName( $"{parent.Name} {name}" );
		if ( !batch.Build(builder,mount.Materials) ) return;
		Attach(parent,batch,name,shadow,attach,builder.Create());
	}

	void Attach(GameObject parent,HdBatch batch,string name,bool shadow,bool attach,Model model)
	{
		var go = attach ? parent : new GameObject(parent,true,name);
		if ( batch.Placements.Count>0 )
			picks[go] = (integrating,batch.Placements.Select(p=>p.End).ToArray(),batch.Placements.Select(p=>p.Label).ToArray());
		if ( !attach ) go.Tags.Add(name == "Ground" ? "rs_ground" : "rs_platform");
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = shadow ? ModelRenderer.ShadowRenderType.On : ModelRenderer.ShadowRenderType.Off;
		batch.AttachContacts(go);
		if ( batch.CollisionModel == null && batch.Indices.Count == 0 ) return;
		var collider = go.AddComponent<ModelCollider>();
		collider.Model = batch.CollisionModel ?? model;
		collider.Static = true;
	}

	protected override void OnDestroy()
	{
		waterField?.Dispose();
		foreach ( var actor in actors.Values ) if ( actor.IsValid() ) actor.Destroy();
	}
}
