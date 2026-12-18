using Sandbox.Npcs.Layers;

namespace RuneScape;

public sealed partial class RuneScapeMount : BaseGameMount
{
	static partial void ReadLocal( string name, ref byte[] bytes );

	internal static byte[] Data( string name )
	{
		byte[] bytes = null;
		ReadLocal( name, ref bytes );
		return bytes;
	}

	public override string Ident => "rs530";
	public override string Title => "2009Scape";

	protected override void Initialize( InitializeContext context ) => IsInstalled = true;
	protected override void Shutdown() { }

	protected override Task Mount( MountContext context )
	{
		if ( Data( "goblin" ) is null )
		{
			Log.Warning( "Run RuneScape/Prepare.py before mounting 2009Scape" );
			return Task.CompletedTask;
		}
		context.Add( ResourceType.Model, "models/goblin.vmdl", new GoblinModel() );
		foreach ( var sound in new[] { "attack", "hurt", "death" } )
			context.Add( ResourceType.Sound, $"sounds/{sound}.vsnd", new GoblinSound( sound ) );
		var prefab = new GoblinPrefab();
		prefab.Tags.Add( "npc" );
		context.Add( ResourceType.PrefabFile, "entities/npcs/lumbridge_goblin.prefab", prefab );
		IsMounted = true;
		return Task.CompletedTask;
	}
}

internal sealed class GoblinSound( string name ) : ResourceLoader<RuneScapeMount>
{
	protected override object Load() => SoundFile.FromWav( Path, RuneScapeMount.Data( name ) );
}

internal sealed class GoblinPrefab : ResourceLoader<RuneScapeMount>
{
	protected override object Load()
	{
		const string model = "mount://rs530/models/goblin.vmdl";
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", "Lumbridge Goblin" ).WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", model ).WithMetadata( "PreviewSequence", "idle" );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Lumbridge Goblin" );
			root.Tags.Add( "npc" );
			root.NetworkMode = NetworkMode.Object;
			var renderer = root.AddComponent<SkinnedModelRenderer>();
			renderer.Model = Model.Load( model );
			renderer.UseAnimGraph = false;
			var hitboxes = root.AddComponent<ModelHitboxes>();
			hitboxes.Renderer = renderer;
			hitboxes.Target = root;

			// Weapon traces skip this hull and test the animated bones instead.
			var hull = new GameObject( root, true, "Movement hull" );
			hull.Tags.Add( "playercontroller" );
			var collider = hull.AddComponent<BoxCollider>();
			collider.Surface = GameResource.Load<Surface>( "surfaces/flesh.surface" );
			collider.Center = Vector3.Up * 24 * LumbridgeGoblin.Size;
			collider.Scale = new Vector3( 24, 24, 48 ) * LumbridgeGoblin.Size;
			var mover = root.AddComponent<Rigidbody>();
			mover.MassOverride = 26.5f;
			mover.EnableImpactDamage = false;
			mover.Locking = new PhysicsLock { Pitch = true, Roll = true };
			var agent = root.AddComponent<NavMeshAgent>();
			agent.Radius = 12 * LumbridgeGoblin.Size;
			agent.Height = 48 * LumbridgeGoblin.Size;
			var navigation = root.AddComponent<NavigationLayer>();
			navigation.MovementMode = NavigationLayer.MovementModes.Physics;
			navigation.RunSpeed = 85;
			var npc = root.AddComponent<LumbridgeGoblin>();
			npc.DisplayName = "Lumbridge Goblin";
			npc.Health = npc.MaxHealth = 5;
			npc.EyeHeight = 40 * LumbridgeGoblin.Size;
			npc.Renderer = renderer;
			npc.Mover = mover;
		}
		return builder.Create();
	}
}
