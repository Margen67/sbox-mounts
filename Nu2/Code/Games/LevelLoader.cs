using System;

namespace Nu2;

internal sealed class LevelLoader( string file, string stem, string entrance = null ) : SceneLoader<CompleteSaga>
{
	public override string Title => stem == "levels/map/map/map" ? "Mos Eisley Cantina" : System.IO.Path.GetFileName( stem );

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Scene;
		if ( entrance != null || !name.StartsWith( "via_" ) || !name.EndsWith( ".scene" ) || name.Length <= 10 ) return null;
		return new LevelLoader( file, stem, name[4..^6] );
	}

	Model model;
	protected override void OnSceneUnloaded() => model = null;

	protected override void BuildScene()
	{
		var scene = new SceneData( Host.Read( file ), Host.Props( stem ) );
		var collision = new Terrain( Host.Read( stem + ".ter" ), scene );
		model = scene.Build( "nu2/" + stem + "/world", collision );
		var world = new GameObject( true, Title );
		world.AddComponent<ModelRenderer>().Model = model;
		var collider = world.AddComponent<ModelCollider>();
		collider.Static = true;
		collider.Model = model;
		AddLights( world );

		// Connected areas can share a named portal. Chapter entrances normally use start.
		var start = scene.Splines.GetValueOrDefault( "start" )
			?? scene.Splines.FirstOrDefault( pair => pair.Key.EndsWith( ":start", StringComparison.OrdinalIgnoreCase ) ).Value;
		if ( entrance != null && scene.Splines.TryGetValue( entrance, out var arrival ) && arrival.Length >= 6 )
			start = [arrival[4], arrival[5]];
		if ( start is { Length: > 0 } )
		{
			var spawn = new GameObject( world, true, "Start" ) { WorldPosition = start[0] + Vector3.Up * 3 };
			if ( start.Length > 1 ) spawn.WorldRotation = Facing( start[0], start[1] );
			spawn.AddComponent<SpawnPoint>();
		}
		else Log.Warning( $"{file}: no start spline" );

		string spline = null, level = null;
		foreach ( string line in Host.Definitions( stem ).Split( '\n' ) )
		{
			var parts = line.Trim().Split( '"' );
			string value = parts.Length >= 3 ? parts[1] : null;
			switch ( parts[0].Trim().ToLowerInvariant() )
			{
				case "music" when value != null && Host.Music.TryGetValue( value, out var song ):
					world.AddComponent<LevelMusic>().Track = song;
					break;
				case "door_start": spline = level = null; break;
				case "spline": spline = value; break;
				case "level": level = value; break;
				case "door_end" when spline != null && level != null:
					if ( scene.Splines.TryGetValue( spline, out var points ) && points.Length >= 4 )
						AddDoor( world, spline, points, level );
					break;
			}
		}
	}

	void AddLights( GameObject world )
	{
		var ambient = Vector3.Zero;
		int sources = 0;
		try
		{
			if ( Host.Lights( stem ) is { } data )
			{
				foreach ( var light in new LightFile( data ).Read() )
				{
					if ( light.Kind == LightFile.Type.Ambient )
					{
						ambient += light.Color * 0.45f;
						continue;
					}

					var go = new GameObject( world, true, light.Kind.ToString() ) { WorldPosition = light.Position };
					var color = new Color( light.Color.x, light.Color.y, light.Color.z );
					if ( light.Kind is LightFile.Type.Directional or LightFile.Type.Camera )
					{
						// Treat camera-relative lights as fixed fill lights for a shared scene.
						go.WorldRotation = Rotation.LookAt( -light.Direction );
						var sun = go.AddComponent<DirectionalLight>();
						sun.LightColor = color * (light.Kind == LightFile.Type.Camera ? 0.35f : 0.7f);
						sun.SkyColor = Color.Black;
						sun.Shadows = false;
					}
					else
					{
						var point = go.AddComponent<PointLight>();
						point.Radius = light.Range;
						point.LightColor = color * 0.7f;
						point.Shadows = false;
					}
					sources++;
				}
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"{stem}.rtl: {e.Message}" );
		}

		if ( sources == 0 && ambient.LengthSquared == 0 ) ambient = Vector3.One * 0.4f;
		world.AddComponent<AmbientLight>().Color = new Color( ambient.x, ambient.y, ambient.z );
	}

	static Rotation Facing( Vector3 a, Vector3 b )
	{
		var direction = (b - a).WithZ( 0 );
		return direction.LengthSquared < 0.001f ? Rotation.Identity : Rotation.LookAt( direction );
	}

	void AddDoor( GameObject world, string name, Vector3[] points, string level )
	{
		bool local = level.Equals( System.IO.Path.GetFileName( stem ), StringComparison.OrdinalIgnoreCase );
		string destination = Host.Levels.GetValueOrDefault( level );
		if ( local ? points.Length < 6 : destination == null ) return;

		// Four corners outline the portal. The next pair is player one's position and aim.
		var door = new GameObject( world, true, name )
		{
			WorldPosition = (points[0] + points[2]) / 2,
			WorldRotation = Facing( points[0], points[3] )
		};
		var box = door.AddComponent<BoxCollider>();
		box.IsTrigger = true;
		box.Scale = new( points[0].Distance( points[3] ), 24, points[0].Distance( points[1] ) );
		var portal = door.AddComponent<LevelDoor>();
		if ( local )
		{
			portal.Arrival = points[4];
			portal.Direction = Facing( points[4], points[5] );
		}
		else
		{
			bool safe = name.All( c => char.IsAsciiLetterOrDigit( c ) || c == '_' );
			portal.Map = safe ? $"{destination}/via_{name.ToLowerInvariant()}.scene" : destination;
		}
	}
}

[Hide]
public sealed class LevelMusic : Component
{
	[Property] public string Track { get; set; }
	SoundHandle playback;

	protected override void OnStart()
	{
		if ( !Game.IsPlaying || Application.IsHeadless || Scene.IsEditor || Track == null || SoundFile.Load( Track ) is not { } sound ) return;
		playback = Sound.PlayFile( sound );
		if ( !playback.IsValid() ) return;
		playback.ListenLocal = true;
		playback.SpacialBlend = 0;
		playback.DistanceAttenuation = false;
	}

	protected override void OnDisabled() => playback?.Stop();
}

[Hide]
public sealed class LevelDoor : Component, Component.ITriggerListener
{
	[Property] public Vector3 Arrival { get; set; }
	[Property] public Rotation Direction { get; set; }
	[Property] public string Map { get; set; }
	readonly HashSet<Collider> touching = [];
	PlayerController pending;

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !touching.Add( other ) ) return;
		var player = other.GetComponentInParent<PlayerController>();
		if ( player.IsValid() && player.GetComponent<ArrivalGuard>()?.CoolingDown != true ) pending = player;
	}

	internal bool TryLanding( GameObject actor, out Vector3 landing )
	{
		var hull = new BBox( new Vector3( -16, -16, 0 ), new Vector3( 16, 16, 72 ) );
		// Prefer the authored point. Some arrivals sit under the floor or close to a jamb.
		for ( int step = 0; step <= 2; step++ )
		{
			var target = Arrival + Direction.Forward * (step * 16);
			for ( int height = 6; height <= 52; height += 46 )
			{
				var hit = Scene.Trace.Box( hull, target + Vector3.Up * height, target - Vector3.Up * 48 )
					.WithoutTags( "trigger" ).IgnoreGameObjectHierarchy( actor ).Run();
				if ( hit.StartedSolid || !hit.Hit || hit.Normal.z < 0.6f ) continue;
				landing = hit.EndPosition + Vector3.Up;
				return true;
			}
		}
		landing = default;
		return false;
	}

	void ITriggerListener.OnTriggerExit( Collider other ) => touching.Remove( other );

	protected override void OnFixedUpdate()
	{
		var player = pending;
		pending = null;
		if ( !player.IsValid() || player.GetComponent<ArrivalGuard>()?.CoolingDown == true ) return;
		if ( !string.IsNullOrEmpty( Map ) )
		{
			var previous = LaunchArguments.Map;
			LaunchArguments.Map = Map;
			if ( GetComponentInParent<MapInstance>() != null ) Game.Load( Game.Ident, keepClients: true );
			else if ( !Game.ChangeScene( Map ) ) LaunchArguments.Map = previous;
			return;
		}

		if ( !TryLanding( player.GameObject, out var landing ) ) return;
		var guard = player.GetComponent<ArrivalGuard>() ?? player.GameObject.AddComponent<ArrivalGuard>();
		guard.Delay();
		player.WorldPosition = landing;
		player.EyeAngles = Direction.Angles();
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
		player.Transform.ClearInterpolation();
	}
}

[Hide]
public sealed class ArrivalGuard : Component
{
	TimeUntil ready;
	internal bool CoolingDown => !ready;
	internal void Delay() => ready = 0.5f;
}
