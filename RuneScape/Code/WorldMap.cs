using Sandbox.Rendering;
namespace RuneScape;

internal sealed class WorldMap : SceneLoader<RuneScapeMount>
{
	protected override void BuildScene()
	{
		var root = new GameObject( true,"2009Scape" );
		root.AddComponent<RegionStream>();
		var start = RegionData.Read( Host.Reader(),50,50,Host.RegionKeys );
		var spawn = new GameObject( root,true,"Lumbridge" );
		spawn.LocalPosition = WorldTerrain.Local(0.5f,0.5f,start.Tiles[0,32,32].Height) + Vector3.Up*8;
		spawn.AddComponent<SpawnPoint>();
	}
}

public sealed class RegionStream : Component
{
	RuneScapeMount mount;
	Cache530 reader;
	readonly Dictionary<(int,int),RegionData> regions = new();
	readonly Dictionary<(int,int),GameObject> loaded = new();
	readonly Dictionary<(int,int),HdBatch> parts = new();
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

	protected override void OnStart()
	{
		mount = Sandbox.Mounting.Directory.Get( "2009scape" ) as RuneScapeMount;
		if ( mount == null || !mount.IsMounted ) { Enabled = false; return; }
		reader = mount.Reader();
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
		Load(50,50);
	}

	static (int,int) Region( Vector3 position ) =>
		((int)MathF.Floor((3232+position.y/WorldTerrain.TileSize)/64),
		 (int)MathF.Floor((3232-position.x/WorldTerrain.TileSize)/64));

	void UpdateRegions()
	{
		refresh = 0.25f;
		wanted.Clear();
		var focus = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : WorldPosition;
		var center = Region(focus);
		void Include( (int x,int y) key )
		{
			wanted.Add(key);
			for ( int x = key.x-1; x <= key.x+1; x++ )
			for ( int y = key.y-1; y <= key.y+1; y++ ) wanted.Add((x,y));
		}
		Include(center);
		if ( Networking.IsHost )
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				if ( player.Active ) Include(Region(player.WorldPosition));
		foreach ( var key in loaded.Keys.Where( k => !wanted.Contains(k) ).ToArray() )
		{
			loaded[key]?.Destroy();
			loaded.Remove(key);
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
		if ( environment != center && Data(center.Item1,center.Item2) is { } data )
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
		foreach ( var (x,y) in wanted )
		{
			if ( loaded.ContainsKey((x,y)) ) continue;
			Load(x,y);
			break;
		}
		for ( int i = 0; i < 3 && pending.Count != 0; i++ )
		{
			var (parent,spawn,position) = pending.Dequeue();
			if ( actors.ContainsKey(spawn) || !parent.IsValid() || !mount.Npcs.TryGetValue(spawn.Id,out var npc) ) continue;
			string path = npc.ObjectNpc ? $"entities/object_npcs/{spawn.Id}" : $"entities/npcs/{npc.Prefab}";
			string prefab = $"mount://2009scape/{path}.prefab";
			if ( mount.GetByPath(prefab) == null || PrefabFile.Load(prefab) == null ) continue;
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

	RegionData Data( int x,int y )
	{
		if ( regions.TryGetValue((x,y),out var data) ) return data;
		try { return regions[(x,y)] = RegionData.Read(reader,x,y,mount.RegionKeys); }
		catch ( Exception e )
		{
			Log.Warning( $"Region {x},{y}: {e.Message}" );
			return regions[(x,y)] = null;
		}
	}

	void Load( int x,int y )
	{
		var area = Data(x,y);
		if ( area == null ) { loaded[(x,y)] = null; return; }
		for ( int a = x-1; a <= x+1; a++ )
		for ( int b = y-1; b <= y+1; b++ ) Data(a,b);
		var root = new GameObject( GameObject,true,$"Region {x} {y}" );
		root.LocalPosition = WorldTerrain.Origin(x,y);
		loaded[(x,y)] = root;
		var terrain = new WorldTerrain(mount,regions,x,y);
		var ground = new HdBatch();
		for ( int plane = area.Bed == null ? 0 : -1; plane < 4; plane++ ) terrain.Ground(ground,plane);
		Build(root,ground,"Ground",true);
		var scenery = new HdBatch();
		var decor = new HdBatch();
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
			{
				var sound = new GameObject(root,true,"Area sound");
				sound.LocalPosition = origin;
				sound.AddComponent<AreaSound>().Source = obj;
			}
			if ( model < 0 && obj.Models.Length == 0 ) continue;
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
				(obj.Shadow ? scenery : decor).Place(mesh,origin,rot,solid,mirror,obj.Contour ? Contour : null);
			}
			Place(loc.Angle+(loc.Shape == 7 ? 2 : 0),loc.Shape==2);
			if ( loc.Shape is 2 or 8 ) Place(loc.Angle+(loc.Shape==2 ? 1 : 2),false);
		}
		Build(root,scenery,"Scenery",true);
		Build(root,decor,"Non-shadow scenery",false);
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

	void Build( GameObject parent,HdBatch batch,string name,bool shadow )
	{
		var builder = Model.Builder.WithName( $"{parent.Name} {name}" );
		if ( !batch.Build(builder,mount.Materials) ) return;
		var model = builder.Create();
		var go = new GameObject(parent,true,name);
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
