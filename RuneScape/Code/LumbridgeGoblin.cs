namespace RuneScape;

public sealed class LumbridgeGoblin : Component, Component.IDamageable
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public Rigidbody Mover { get; set; }
	[Sync] public int Health { get; private set; } = 5;
	PlayerController victim;
	TimeUntil cooldown, impact, busy;
	float deathTime;
	string current;

	protected override void OnStart()
	{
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
		if ( sound.IsValid() ) sound.Position = WorldPosition + Vector3.Up * 30;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( IsProxy || Health <= 0 || damage.Damage <= 0 ) return;
		Health = Math.Max( 0, Health - (int)MathF.Ceiling( damage.Damage / 10f ) );
		if ( Health > 0 && current == "attack" && !busy ) return;
		victim = null;
		Play( Health == 0 ? "death" : "hurt" );
		busy = 0.35f;
	}

	bool Visible( PlayerController player )
	{
		var lift = Vector3.Up * 30;
		var trace = Scene.Trace.Ray( WorldPosition + lift, player.WorldPosition + lift )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		return !trace.Hit || trace.GameObject?.GetComponentInParent<PlayerController>() == player;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		if ( Health <= 0 )
		{
			deathTime += Time.Delta;
			if ( deathTime >= 1.8f ) Ragdoll();
			return;
		}

		// Leave airborne and frozen bodies under physics control.
		if ( !Mover.MotionEnabled || Mover.Velocity.z > 10 || !Scene.Trace.Ray( WorldPosition + Vector3.Up * 2, WorldPosition - Vector3.Up * 3 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().Hit )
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

	void Ragdoll()
	{
		Mover.Enabled = false;
		var corpse = new GameObject( false, "Goblin corpse" );
		corpse.Tags.Add( "ragdoll", "removable" );
		corpse.WorldTransform = Renderer.WorldTransform;
		var skin = corpse.AddComponent<SkinnedModelRenderer>();
		skin.Model = Renderer.Model;
		skin.CopyFrom( Renderer );
		skin.UseAnimGraph = false;
		var physics = corpse.AddComponent<ModelPhysics>();
		physics.Renderer = skin;
		physics.Model = skin.Model;
		using ( Scene.BatchGroup() ) corpse.Enabled = true;
		physics.CopyBonesFrom( Renderer, true );
		corpse.NetworkSpawn( true, null );
		GameObject.Destroy();
	}
}
