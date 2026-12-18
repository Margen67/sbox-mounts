using Sandbox.Npcs;

namespace RuneScape;

public sealed class LumbridgeGoblin : BaseNpc
{
	internal const float Size = 1.3f;
	[Property] public Rigidbody Mover { get; set; }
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
		Renderer.Sequence.Name = clip;
		Renderer.Sequence.Looping = clip is "idle" or "walk";
		Renderer.Sequence.Time = 0;
		if ( clip is "idle" or "walk" || Application.IsHeadless ) return;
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
		Play( "hurt" );
		busy = 0.35f;
	}

	protected override bool BeginDeathSequence( Component.IDamageable.DeathEvent death )
	{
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
			if ( deathTime >= 1.8f ) FinishDeath();
			return;
		}

		// Leave airborne and frozen bodies under physics control.
		if ( PhysicsCarrier.IsValid() || !Mover.MotionEnabled || IsAirborne )
		{
			victim = null;
			if ( current != "idle" && busy ) Play( "idle" );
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
					Attacker = GameObject, Weapon = GameObject, Damage = 1,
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
					next = "attack";
					victim = nearest;
					impact = 0.45f;
					busy = 0.72f;
					cooldown = 3;
				}
			}
			if ( current != next ) Play( next );
		}
		Mover.Velocity += (velocity - Mover.Velocity.WithZ( 0 )).ClampLength( 900 * Time.Delta );
	}

}
