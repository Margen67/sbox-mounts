using Sandbox.Npcs.Layers;
using Sandbox.Npcs;

namespace RuneScape;

public sealed class RuneScapeMount : BaseGameMount
{
	BaseFileSystem steam;
	internal Cache530 Reader() => new( steam );

	public override string Ident => "rs530";
	public override string Title => "2009Scape";

	protected override void Initialize( InitializeContext context )
	{
		// s&box exposes its Steam installation through a read-only filesystem.
		steam = context.GetFileSystem( 590830 );
		IsInstalled = Cache530.Available( steam );
		if ( !IsInstalled ) Log.Warning( "Check cache and configs junctions under mounts/RuneScape/Assets/rs530" );
	}

	protected override void Shutdown() => steam = null;

	protected override Task Mount( MountContext context )
	{
		if ( !IsInstalled ) return Task.CompletedTask;
		var reader = Reader();
		var models = reader.Table( 7 );
		var definitions = NpcDefinition.Load( reader );
		int props = 0, actors = 0;
		foreach ( int id in models.Keys )
		{
			if ( Empty.Contains( id ) ) continue;
			context.Add( ResourceType.Model, $"models/parts/{id / 100:D3}/{id}.vmdl", new CacheModel( id ) );
			props++;
		}
		foreach ( var definition in definitions.Values )
		{
			if ( !definition.Models.Any( m => !Empty.Contains( m ) ) ) continue;
			context.Add( ResourceType.Model, definition.Model, new CacheModel( definition.Id, definition ) );
			var prefab = new NpcPrefab( definition );
			prefab.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/npcs/{definition.Prefab}.prefab", prefab );
			actors++;
		}
		if ( definitions.TryGetValue( 1769, out var goblin ) && goblin.Audio.Length == 3 )
		{
			string[] names = ["attack","hurt","death"];
			for ( int i = 0; i < names.Length; i++ )
				context.Add( ResourceType.Sound, $"sounds/{names[i]}.vsnd", new GoblinSound( goblin.Audio[i] ) );
		}
		Log.Info( $"Loaded {definitions.Count} NPC definitions, registered {actors} NPCs and {props} model props" );
		IsMounted = true;
		return Task.CompletedTask;
	}

	// Revision 530 placeholders with no visible triangles. Avoid decompressing
	// every mesh during startup just to identify the empty entries.
	static readonly HashSet<int> Empty =
	[
		1077, 1105, 2214, 2215, 4420, 4873, 6511, 6932, 7630, 14775, 15553, 15554, 15555, 15556,
		16510, 17617, 18595, 23856, 25362, 25363, 26844, 26876, 27749, 27841, 27917, 28002,
		41153, 41154, 41206, 42733, 42736, 45131
	];
}

internal sealed class NpcPrefab( NpcDefinition definition ) : ResourceLoader<RuneScapeMount>
{
	protected override object Load()
	{
		string model = $"mount://rs530/{definition.Model}";
		string title = definition.Id == 1769 ? "Lumbridge Goblin" : $"{definition.Name} ({definition.Id})";
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", title ).WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", model ).WithMetadata( "PreviewSequence", "idle" );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title );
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
			var dimensions = renderer.Model.Bounds.Size;
			float height = definition.Id == 1769 ? 48 * RuneNpc.Size : Math.Clamp( dimensions.z, 8, 512 );
			float radius = definition.Id == 1769 ? 12 * RuneNpc.Size : Math.Clamp( Math.Min( dimensions.x, dimensions.y ) * 0.35f, 4, 128 );
			collider.Center = Vector3.Up * (height / 2);
			collider.Scale = new Vector3( radius * 2, radius * 2, height );
			var mover = root.AddComponent<Rigidbody>();
			mover.MassOverride = 26.5f;
			mover.EnableImpactDamage = false;
			mover.Locking = new PhysicsLock { Pitch = true, Roll = true };
			var agent = root.AddComponent<NavMeshAgent>();
			agent.Radius = radius;
			agent.Height = height;
			var navigation = root.AddComponent<NavigationLayer>();
			navigation.MovementMode = NavigationLayer.MovementModes.Physics;
			navigation.RunSpeed = 85;
			var npc = root.AddComponent<RuneNpc>();
			npc.DisplayName = title;
			npc.Health = npc.MaxHealth = definition.Hp;
			npc.Faction = definition.Attack ? Factions.Enemy : Factions.Ally;
			npc.AttackInterval = definition.AttackTicks * 0.6f;
			npc.MaxHit = definition.MaxHit;
			npc.HasSounds = definition.Id == 1769 && definition.Audio.Length == 3;
			npc.EyeHeight = height * 0.83f;
			npc.Renderer = renderer;
			npc.Mover = mover;
		}
		return builder.Create();
	}
}
