using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace RuneScape;

public sealed class RuneNpc : BaseNpc, Component.IPressable
{
	[ConVar( "rs.scale", ConVarFlags.Saved, Min = 0.1f, Max = 5f, Help = "Scale for newly loaded 2009Scape meshes. Restart to refresh cached models." )]
	public static float Size { get; set; } = 1.1f;
	[Property] public Rigidbody Mover { get; set; }
	[Property] public float AttackInterval { get; set; }
	[Property] public int MaxHit { get; set; }
	[Property] public int[] Audio { get; set; } = [];
	[Property] public int DefinitionId { get; set; }
	[Property] public bool Swimmer { get; set; }
	RegionStream stream;
	[Property] public bool Mobile { get; set; }
	[Property] public bool Attackable { get; set; }
	[Property] public bool Aggressive { get; set; }
	[Property] public float Reach { get; set; }
	PlayerController attacker;
	[Sync] public GameObject Leader { get; private set; }
	public bool Friendly => Faction == Factions.Ally;

	bool IPressable.CanPress( IPressable.Event e ) => Friendly && Mobile && !dying;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => !Friendly || !Mobile ? null :
		Leader.IsValid() ? new IPressable.Tooltip( "#npc.action.stop_following", "person_off", null )
			: new IPressable.Tooltip( "#npc.action.follow", "follow_the_signs", null );

	bool IPressable.Press( IPressable.Event e )
	{
		ToggleFollow( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void ToggleFollow( GameObject source )
	{
		if ( !Friendly || !Mobile || dying || !source.IsValid() ) return;
		var player = source.Root.GetComponent<PlayerController>();
		if ( !player.IsValid() || (Networking.IsActive && Rpc.Caller != null && player.Network.Owner != Rpc.Caller) ) return;
		Leader = Leader == player.GameObject ? null : player.GameObject;
		EndCurrentSchedule();
		if ( !Leader.IsValid() ) Movement?.Stop();
	}

	protected override BaseSchedule SelectSchedule()
	{
		if ( !Friendly || !Mobile || !Leader.IsValid() ) return base.SelectSchedule();
		var follow = GetSchedule<FollowSchedule>();
		follow.Target = Leader;
		return follow;
	}

	bool dying;
	PlayerController victim;
	TimeUntil cooldown, impact, busy;

	string current;

	protected override void OnStart()
	{
		base.OnStart();
		home = WorldPosition;
		stream = Scene.GetAllComponents<RegionStream>().FirstOrDefault();
		if ( Swimmer && stream.IsValid() && !stream.WaterAt(home).HasValue )
		{
			// Some placements sit on a bank adjacent to the actual water overlay.
			var nearest = home;
			float distance = float.MaxValue;
			for ( int x = -3; x <= 3; x++ )
			for ( int y = -3; y <= 3; y++ )
			{
				var point = home+new Vector3(x,y,0)*WorldTerrain.TileSize;
				if ( point.Distance(home) >= distance || !stream.WaterAt(point).HasValue ) continue;
				nearest = point;
				distance = point.Distance(home);
			}
			home = nearest;
		}
		if ( Swimmer && stream.IsValid() && stream.WaterAt(home) is float height )
		{
			Mover.Gravity = false;
			WorldPosition = home = home.WithZ(height);
		}
		else Swimmer = false;
		nextRoam = Game.Random.Next( 5,15 ) * 0.6f;
		if ( !IsProxy ) Play( "idle" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Play( string clip )
	{
		current = clip;
		if ( !Renderer.Sequence.SequenceNames.Contains( clip ) )
		{
			if ( !Renderer.Sequence.SequenceNames.Contains( "idle" ) ) return;
			clip = "idle";
		}
		Renderer.Sequence.Name = clip;
		Renderer.Sequence.Looping = clip is "idle" or "walk";
		Renderer.Sequence.Time = 0;
		int index = clip switch { "attack" => 0, "hurt" => 1, "death" => 2, _ => -1 };
		if ( index < 0 || index >= Audio.Length || Audio[index] <= 0 || Application.IsHeadless ) return;
		var file = SoundFile.Load( $"mount://2009scape/sounds/{Audio[index]}.vsnd" );
		if ( !file.IsValid() ) return;
		var sound = Sound.PlayFile( file );
		if ( sound.IsValid() ) sound.Position = WorldPosition + Vector3.Up * 30 * Size;
	}

	protected override void OnDamaging( Component.IDamageable.DamageEvent damage )
	{
		if ( dying )
		{
			damage.Cancelled = true;
			return;
		}
		base.OnDamaging( damage );
		if ( damage.AcceptedDamage > 0 )
			damage.AcceptedDamage = MathF.Ceiling( damage.AcceptedDamage / 10f );
	}

	protected override void OnDamaged( Component.IDamageable.DamageEvent damage )
	{
		if ( !Attackable || dying ) return;
		base.OnDamaged( damage );
		var source = damage.DamageInfo.Attacker;
		if ( source.IsValid() && source.GetComponentInParent<PlayerController>() is { } player )
			attacker = player;
		if ( Health <= 0 || current == "attack" && !busy ) return;
		victim = null;
		if ( Renderer.Sequence.SequenceNames.Contains( "hurt" ) ) Play( "hurt" );
		busy = 0.35f;
	}

	protected override bool BeginDeathSequence( Component.IDamageable.DeathEvent death )
	{
		dying = true;
		victim = null;
		EndCurrentSchedule();
		Movement?.Stop();
		if ( Audio.Length > 2 && Audio[2] > 0 ) DeathSound();
		Renderer.PlaybackRate = 0;
		return false;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void DeathSound()
	{
		if ( Application.IsHeadless ) return;
		var file = SoundFile.Load($"mount://2009scape/sounds/{Audio[2]}.vsnd");
		if ( !file.IsValid() ) return;
		var sound = Sound.PlayFile(file);
		if ( sound.IsValid() ) sound.Position = WorldPosition;
	}

	Vector3 home, destination;
	TimeUntil nextRoam;
	bool walking;

	Vector3 Wander()
	{
		if ( !Mobile || !busy || Leader.IsValid() ) return Vector3.Zero;
		float tile = Size * 42.5f;
		if ( nextRoam )
		{
			nextRoam = 0.6f;
			if ( Game.Random.Next(2) == 0 ) return Vector3.Zero;
			nextRoam = Game.Random.Next(5,15)*0.6f;
			destination = home + new Vector3( Game.Random.Next(-5,6), Game.Random.Next(-5,6), 0 ) * tile;
			walking = true;
		}
		if ( !walking ) return Vector3.Zero;
		var delta = (destination - WorldPosition).WithZ(0);
		if ( delta.Length < 3 || delta.Length > 14*tile ) { walking = false; return Vector3.Zero; }
		var step = delta.Normal*Math.Min( tile/2,delta.Length );
		var origin = WorldPosition + Vector3.Up*12;
		var obstacle = Scene.Trace.Ray( origin,origin+step ).Radius( 4 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags("trigger").Run();
		if ( obstacle.Hit || !SafeStep(WorldPosition+step) ) { walking = false; return Vector3.Zero; }
		WorldRotation = Rotation.LookAt( delta.Normal );
		return delta.Normal * (tile/0.6f);
	}

	bool SafeStep( Vector3 pos )
	{
		float? water = stream.IsValid() ? stream.WaterAt(pos) : null;
		if ( Swimmer ) return water.HasValue;
		if ( stream.IsValid() && water.HasValue && pos.z <= water.Value+4 ) return false;
		var hit = Scene.Trace.Ray(pos+Vector3.Up*14,pos-Vector3.Up*14)
			.IgnoreGameObjectHierarchy(GameObject).WithoutTags("trigger","playercontroller","npc").Run();
		return hit.Hit && hit.Normal.z > 0.65f && (!water.HasValue || hit.EndPosition.z > water.Value+1);
	}

	bool Reachable( Vector3 target )
	{
		if ( Math.Abs(target.z-WorldPosition.z) > 28 ) return false;
		var delta = target-WorldPosition;
		if ( !Mobile && delta.Length > Reach ) return false;
		int steps = (int)Math.Ceiling(delta.Length/18);
		for ( int i = 1; i < steps; i++ )
			if ( !SafeStep(WorldPosition+delta*((float)i/steps)) ) return false;
		return true;
	}

	bool Visible( PlayerController player )
	{
		var lift = Vector3.Up * 30 * Size;
		var trace = Scene.Trace.Ray( WorldPosition + lift, player.WorldPosition + lift )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		return !trace.Hit || trace.GameObject?.GetComponentInParent<PlayerController>() == player;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		if ( dying ) return;
		if ( Swimmer && stream.IsValid() && !PhysicsCarrier.IsValid() )
		{
			if ( stream.WaterAt(WorldPosition) is float z ) WorldPosition = WorldPosition.WithZ(z);
			else WorldPosition = home;
			Mover.Velocity = Mover.Velocity.WithZ(0);
		}

		// Leave airborne and frozen bodies under physics control.
		if ( !Mobile && !Attackable ) return;
		if ( Mobile && (PhysicsCarrier.IsValid() || !Mover.MotionEnabled || (!Swimmer && IsAirborne)) )
		{
			victim = null;
			if ( current != "idle" && busy ) Play( "idle" );
			return;
		}
		if ( Friendly )
		{
			// Native follow handles navigable maps. Flat sandbox test maps can
			// lack navigation data, so approach a visible leader directly there.
			if ( Leader.IsValid() && Scene.NavMesh.GetClosestPoint( WorldPosition ) == null )
			{
				var delta = (Leader.WorldPosition - WorldPosition).WithZ( 0 );
				var player = Leader.GetComponent<PlayerController>();
				if ( delta.Length > 85 && player.IsValid() && Visible( player ) && SafeStep(WorldPosition+delta.Normal*20) )
				{
					WorldRotation = Rotation.LookAt( delta.Normal );
					Mover.Velocity = (delta.Normal * 85).WithZ( Mover.Velocity.z );
				}
			}
			if ( Leader.IsValid() && !Mover.Velocity.WithZ(0).IsNearlyZero() &&
				!SafeStep(WorldPosition+Mover.Velocity.WithZ(0).Normal*20) )
				Mover.Velocity = Vector3.Up*Mover.Velocity.z;
			if ( !Leader.IsValid() )
			{
				var desired = Wander();
				Mover.Velocity += (desired - Mover.Velocity.WithZ(0)).ClampLength(900*Time.Delta);
			}
			string motion = Mover.Velocity.WithZ( 0 ).Length > 5 ? "walk" : "idle";
			if ( busy && current != motion ) Play( motion );
			return;
		}
		Vector3 velocity = Vector3.Zero;
		if ( victim.IsValid() && impact )
		{
			var target = victim;
			victim = null;
			if ( WorldPosition.Distance( target.WorldPosition ) < Reach + 16 && Visible( target ) )
				target.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo
				{
					Attacker = GameObject, Weapon = GameObject, Damage = MaxHit,
					Origin = WorldPosition, Position = target.WorldPosition
				} );
		}

		if ( busy )
		{
			PlayerController nearest = null;
			float distance = Math.Max( 480, Reach + 16 );
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				if ( !Aggressive && player != attacker ) continue;
				float d = WorldPosition.Distance( player.WorldPosition );
				if ( !player.Active || d >= distance || !Visible( player ) || (player != attacker && !Reachable(player.WorldPosition)) ) continue;
				distance = d;
				nearest = player;
			}
			string next = "idle";
			if ( nearest.IsValid() )
			{
				var direction = (nearest.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
				if ( !direction.IsNearlyZero() ) WorldRotation = Rotation.LookAt( direction );
				if ( distance > Reach )
				{
					if ( Mobile && SafeStep(WorldPosition+direction*20) )
					{
						velocity = direction * 85;
						next = "walk";
					}
				}
				else if ( cooldown )
				{
					next = Renderer.Sequence.SequenceNames.Contains( "attack" ) ? "attack" : "idle";
					victim = nearest;
					impact = 0.45f;
					busy = 0.72f;
					cooldown = AttackInterval;
				}
			}
			else if ( Mobile )
			{
				velocity = Wander();
				if ( !velocity.IsNearlyZero() ) next = "walk";
			}
			if ( current != next ) Play( next );
		}
		if ( Mobile ) Mover.Velocity += (velocity - Mover.Velocity.WithZ( 0 )).ClampLength( 900 * Time.Delta );
	}

}
