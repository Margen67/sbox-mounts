using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace RuneScape;

public sealed class RuneNpc : BaseNpc, Component.IPressable
{
	internal const float Size = 1.3f;
	[Property] public Rigidbody Mover { get; set; }
	[Property] public float AttackInterval { get; set; }
	[Property] public int MaxHit { get; set; }
	[Property] public bool HasSounds { get; set; }
	[Sync] public GameObject Leader { get; private set; }
	public bool Friendly => Faction == Factions.Ally;

	bool IPressable.CanPress( IPressable.Event e ) => Friendly && !dying;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => !Friendly ? null :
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
		if ( !Friendly || dying || !source.IsValid() ) return;
		var player = source.Root.GetComponent<PlayerController>();
		if ( !player.IsValid() || (Networking.IsActive && Rpc.Caller != null && player.Network.Owner != Rpc.Caller) ) return;
		Leader = Leader == player.GameObject ? null : player.GameObject;
		EndCurrentSchedule();
		if ( !Leader.IsValid() ) Movement?.Stop();
	}

	protected override BaseSchedule SelectSchedule()
	{
		if ( !Friendly || !Leader.IsValid() ) return base.SelectSchedule();
		var follow = GetSchedule<FollowSchedule>();
		follow.Target = Leader;
		return follow;
	}

	bool dying;
	PlayerController victim;
	TimeUntil cooldown, impact, busy;
	float deathTime;
	string current;

	protected override void OnStart()
	{
		base.OnStart();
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
		if ( !HasSounds || clip is "idle" or "walk" || Application.IsHeadless ) return;
		var file = SoundFile.Load( $"mount://rs530/sounds/{clip}.vsnd" );
		var sound = Sound.PlayFile( file );
		if ( sound.IsValid() ) sound.Position = WorldPosition + Vector3.Up * 30 * Size;
	}

	protected override void OnDamaging( Component.IDamageable.DamageEvent damage )
	{
		base.OnDamaging( damage );
		if ( damage.AcceptedDamage > 0 )
			damage.AcceptedDamage = MathF.Ceiling( damage.AcceptedDamage / 10f );
	}

	protected override void OnDamaged( Component.IDamageable.DamageEvent damage )
	{
		base.OnDamaged( damage );
		if ( Health <= 0 || current == "attack" && !busy ) return;
		victim = null;
		if ( Renderer.Sequence.SequenceNames.Contains( "hurt" ) ) Play( "hurt" );
		busy = 0.35f;
	}

	protected override bool BeginDeathSequence( Component.IDamageable.DeathEvent death )
	{
		if ( !Renderer.Sequence.SequenceNames.Contains( "death" ) ) return false;
		dying = true;
		victim = null;
		Play( "death" );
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
		if ( dying )
		{
			deathTime += Time.Delta;
			if ( deathTime >= Renderer.Sequence.Duration ) FinishDeath();
			return;
		}

		// Leave airborne and frozen bodies under physics control.
		if ( PhysicsCarrier.IsValid() || !Mover.MotionEnabled || IsAirborne )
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
				if ( delta.Length > 85 && player.IsValid() && Visible( player ) )
				{
					WorldRotation = Rotation.LookAt( delta.Normal );
					Mover.Velocity = (delta.Normal * 85).WithZ( Mover.Velocity.z );
				}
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
			if ( WorldPosition.Distance( target.WorldPosition ) < 60 && Visible( target ) )
				target.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo
				{
					Attacker = GameObject, Weapon = GameObject, Damage = MaxHit,
					Origin = WorldPosition, Position = target.WorldPosition
				} );
		}

		if ( busy )
		{
			PlayerController nearest = null;
			float distance = 480;
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				float d = WorldPosition.Distance( player.WorldPosition );
				if ( !player.Active || d >= distance || !Visible( player ) ) continue;
				distance = d;
				nearest = player;
			}
			string next = "idle";
			if ( nearest.IsValid() )
			{
				var direction = (nearest.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
				if ( !direction.IsNearlyZero() ) WorldRotation = Rotation.LookAt( direction );
				if ( distance > 44 )
				{
					velocity = direction * 85;
					next = "walk";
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
			if ( current != next ) Play( next );
		}
		Mover.Velocity += (velocity - Mover.Velocity.WithZ( 0 )).ClampLength( 900 * Time.Delta );
	}

}
