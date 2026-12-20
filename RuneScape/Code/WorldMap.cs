using Sandbox.Rendering;
namespace RuneScape;

internal sealed class WorldMap( string name,int tileX,int tileY ) : SceneLoader<RuneScapeMount>
{
	internal static readonly Dictionary<string,(int X,int Y)> Places = new(StringComparer.OrdinalIgnoreCase)
	{
		["Lumbridge"] = (3232,3232), ["Varrock"] = (3210,3424), ["Falador"] = (2964,3378),
		["Draynor"] = (3093,3244), ["AlKharid"] = (3293,3174), ["Edgeville"] = (3093,3493),
		["Camelot"] = (2757,3477), ["Ardougne"] = (2662,3305), ["Yanille"] = (2605,3093)
	};

	protected override void BuildScene()
	{
		var root = new GameObject( true,"2009Scape" );
		var stream = root.AddComponent<RegionStream>();
		stream.StartX = tileX>>6;
		stream.StartY = tileY>>6;
		var start = RegionData.Read( Host.Maps,tileX>>6,tileY>>6,Host.RegionKeys );
		stream.Seed(start);
		var spawn = new GameObject( root,true,name );
		spawn.LocalPosition = WorldTerrain.Local(tileX-3231.5f,tileY-3231.5f,start.Tiles[0,tileX&63,tileY&63].Height) + Vector3.Up*8;
		spawn.AddComponent<SpawnPoint>();
	}
}

public sealed partial class RegionStream : Component
{
	RuneScapeMount mount;
	Cache530 reader;
	readonly Dictionary<(int,int),RegionData> regions = new();
	readonly Dictionary<(int,int),GameObject> loaded = new();
	[Property] public int StartX { get; set; } = 50;
	[Property] public int StartY { get; set; } = 50;
	readonly Dictionary<(int,int),Task<RegionData>> reading = new();
	readonly Dictionary<(int,int),Task<Prepared>> building = new();
	readonly Dictionary<(int,int),List<(Vector3 Position,string Label)>> labels = new();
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
		GameObject.AddComponent<RegionMusic>().Initialize(mount);
		var lighting = new GameObject( GameObject,true,"RT4 environment" );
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
		var center = environment == null ? (StartX,StartY) : Region(focus);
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
		foreach ( var key in loaded.Keys.Where( k => !wanted.Contains(k) ).ToArray() )
		{
			loaded[key]?.Destroy();
			loaded.Remove(key);
			labels.Remove(key);
		}
		foreach ( var key in regions.Keys.Where( k => !wanted.Any( w => Math.Abs(k.Item1-w.Item1)<=1 && Math.Abs(k.Item2-w.Item2)<=1 ) ).ToArray() )
			regions.Remove(key);
		foreach ( var (spawn,actor) in actors.ToArray() )
		{
			if ( wanted.Contains((spawn.X>>6,spawn.Y>>6)) ) continue;
			if ( actor.IsValid() && wanted.Contains(Region(actor.WorldPosition)) ) continue;
			if ( actor.IsValid() ) actor.Destroy();
			actors.Remove(spawn);
		}
		if ( environment != center && regions.GetValueOrDefault(center) is { } data )
		{
			environment = center;
			var tint = Rgb(data.Sun);
			sun.WorldRotation = Rotation.LookAt( -data.Direction.Normal );
			sun.LightColor = tint*data.Diffuse;
			ambient.Color = tint*data.Ambient;
			fog.Color = Rgb(data.Fog);
			// RT4 GlobalConfig defaults to 56 tiles and 512 units of fade.
			fog.FogEnabled = fog.DistanceEnabled = true;
			fog.Mode = FogMode.Distance;
			fog.DistanceMetric = FogDistanceMetric.ViewDepth;
			fog.DistanceRange = new Vector2(Math.Max(50,6144-data.Depth),6656)*WorldTerrain.Unit;
			fog.MaximumOpacity = fog.FalloffExponent = 1;
			fog.HeightEnabled = fog.SunLightingEnabled = false;
			fog.ColorSource = FogColorSource.Constant;
			horizon.Set( "g_vHorizon", new Vector3(fog.Color.r,fog.Color.g,fog.Color.b) );
		}
		if ( Scene.Camera.IsValid() && environment.HasValue ) Scene.Camera.BackgroundColor = fog.Color;
	}

	static Color Rgb( int value ) => new( (value>>16&255)/255f,(value>>8&255)/255f,(value&255)/255f );

	protected override void OnUpdate()
	{
		if ( reader == null ) return;
		if ( refresh ) UpdateRegions();
		Pump();
		UpdateTravel();
		DrawLabels();
		for ( int i = 0; i < 3 && pending.Count != 0; i++ )
		{
			var (parent,spawn,position) = pending.Dequeue();
			if ( actors.ContainsKey(spawn) || !parent.IsValid() || !mount.Npcs.TryGetValue(spawn.Id,out var npc) ) continue;
			string path = npc.ObjectNpc ? $"entities/object_npcs/{spawn.Id}" : $"entities/npcs/{npc.Prefab}";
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
			if ( groundHit.Hit ) position = groundHit.EndPosition;
			else if ( npc.Name is not ("Duck" or "Duckling" or "Drake" or "Swan") ) continue;
			var actor = GameObject.Clone( prefab,new CloneConfig(new Transform(position)) );
			if ( !actor.IsValid() ) continue;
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

	sealed class Prepared
	{
		public readonly HdBatch Ground = new(), Scenery = new(), Decor = new();
		public readonly List<(Vector3 Position,string Label)> Labels = new();
		public readonly List<(CatalogEntry Entry,Vector3 Origin)> Sounds = new();
		public readonly List<(CatalogEntry Entry,Vector3 Origin,Rotation Rotation,HdBatch Mesh,bool Solid)> Dynamic = new();
	}

	void Pump()
	{
		foreach ( var (key,task) in reading.ToArray() )
		{
			if ( !task.IsCompleted ) continue;
			reading.Remove(key);
			if ( task.IsFaulted ) Log.Warning($"Region {key}: {task.Exception.GetBaseException().Message}");
			regions[key] = task.IsCompletedSuccessfully ? task.Result : null;
		}
		foreach ( var (key,task) in building.ToArray() )
		{
			if ( !task.IsCompleted ) continue;
			building.Remove(key);
			if ( !wanted.Contains(key) ) continue;
			if ( task.IsFaulted ) Log.Warning($"Mesh {key}: {task.Exception.GetBaseException().Message}");
			if ( task.IsCompletedSuccessfully ) Load(key.Item1,key.Item2,task.Result);
			else loaded[key] = null;
			break;
		}
		foreach ( var (x,y) in wanted )
		{
			if ( loaded.ContainsKey((x,y)) || building.ContainsKey((x,y)) ) continue;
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
		var reader = mount.Reader();
		var parts = new Dictionary<(int,int),HdBatch>();
		var area = snapshot[(x,y)];
		var terrain = new WorldTerrain(mount,snapshot,x,y);
		var result = new Prepared();
		for ( int plane = area.Bed == null ? 0 : -1; plane < 4; plane++ ) terrain.Ground(result.Ground,plane);
		var scenery = result.Scenery;
		var decor = result.Decor;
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
			bool animate = obj.Animation is >= 0 and < 65535 && obj.Models.Length > 0 && (model < 0 || obj.Models[0] == model);
			bool interact = IsDoor(obj) || Portals.ContainsKey(obj.Id);
			string ids = model >= 0 ? model.ToString() : string.Join(",",obj.Models);
			result.Labels.Add((origin,$"O {obj.Id} M {ids}"));
			if ( !parts.TryGetValue((obj.Id,model),out var mesh) )
			{
				var part = model < 0 ? obj : new CatalogEntry(obj.Id) { Models = [model], Colors = obj.Colors, Textures = obj.Textures,
					Scale = obj.Scale,Offset = obj.Offset,Mirror = obj.Mirror };
				var rig = new CacheRig(reader,null,part);
				rig.Read(0);
				parts[(obj.Id,model)] = mesh = CacheModel.MakeMesh(rig,mount.Floors);
			}
			float Contour( Vector3 pos ) => (terrain.Height(pos.y/WorldTerrain.TileSize,-pos.x/WorldTerrain.TileSize,loc.Plane)-h)*WorldTerrain.Unit;
			bool solid = loc.Shape switch
			{
				22 => obj.BlockWalk == 1,
				>=4 and <=8 => false,
				_ => obj.BlockWalk != 0
			};
			void Place( int angle, bool mirror )
			{
				var rot = Rotation.FromYaw(-90*angle-(loc.Shape is 6 or 7 or 8 or 11 ? 45 : 0));
				if ( (animate || interact) && !mirror )
				{
					var local = new HdBatch();
					local.Place(mesh,Vector3.Zero,Rotation.Identity,solid || interact,false,null,SurfaceFor(obj));
					result.Dynamic.Add((obj,origin,rot,local,solid || interact));
				}
				else (obj.Shadow ? scenery : decor).Place(mesh,origin,rot,solid,mirror,obj.Contour ? Contour : null,SurfaceFor(obj));
			}
			Place(loc.Angle+(loc.Shape == 7 ? 2 : 0),loc.Shape==2);
			if ( loc.Shape is 2 or 8 ) Place(loc.Angle+(loc.Shape==2 ? 1 : 2),false);
		}
		var textureIds = result.Ground.TextureIds().Concat(scenery.TextureIds()).Concat(decor.TextureIds())
			.Concat(result.Dynamic.SelectMany(item => item.Mesh.TextureIds()));
		mount.Materials.Prepare(reader,textureIds);
		return result;
	}

	void Load( int x,int y,Prepared data )
	{
		var area = regions[(x,y)];
		var terrain = new WorldTerrain(mount,regions,x,y);
		var root = new GameObject( GameObject,true,$"Region {x} {y}" );
		root.LocalPosition = WorldTerrain.Origin(x,y);
		labels[(x,y)] = data.Labels;
		Build(root,data.Ground,"Ground",true);
		Build(root,data.Scenery,"Scenery",true);
		Build(root,data.Decor,"Non-shadow scenery",false);
		AddWater(root,area);
		foreach ( var (obj,origin) in data.Sounds )
		{
			var sound = new GameObject(root,true,"Area sound");
			sound.LocalPosition = origin;
			sound.AddComponent<AreaSound>().Source = obj;
		}
		foreach ( var (obj,origin,rotation,mesh,solid) in data.Dynamic )
		{
			var go = new GameObject(root,true,obj.Title);
			go.LocalPosition = origin;
			go.LocalRotation = rotation;
			bool animated = obj.Animation is >= 0 and < 65535 && obj.Models.Length > 0;
			string path = $"mount://2009scape/{obj.Model}";
			var model = animated && mount.GetByPath(path) != null ? Model.Load(path) : null;
			if ( model.IsValid() && !model.IsError )
			{
				var renderer = go.AddComponent<SkinnedModelRenderer>();
				renderer.Model = model;
				renderer.UseAnimGraph = false;
				renderer.Sequence.Name = "idle";
				renderer.Sequence.Looping = true;
				if ( solid && mesh.Indices.Count > 0 )
				{
					var builder = Model.Builder.WithName(obj.Title);
					mesh.AddCollision(builder);
					go.AddComponent<ModelCollider>().Model = builder.Create();
				}
			}
			else Build(go,mesh,obj.Title,obj.Shadow,attach:true);
			if ( IsDoor(obj) || Portals.ContainsKey(obj.Id) ) go.AddComponent<WorldAction>().Setup(obj.Id,mesh.Points);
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

	void Build( GameObject parent,HdBatch batch,string name,bool shadow,bool attach = false )
	{
		var builder = Model.Builder.WithName( $"{parent.Name} {name}" );
		if ( !batch.Build(builder,mount.Materials) ) return;
		var model = builder.Create();
		var go = attach ? parent : new GameObject(parent,true,name);
		if ( !attach ) go.Tags.Add(name == "Ground" ? "rs_ground" : "rs_platform");
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = shadow ? ModelRenderer.ShadowRenderType.On : ModelRenderer.ShadowRenderType.Off;
		if ( batch.Indices.Count == 0 ) return;
		var collider = go.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.Static = true;
	}

	protected override void OnDestroy()
	{
		foreach ( var actor in actors.Values ) if ( actor.IsValid() ) actor.Destroy();
	}
}
