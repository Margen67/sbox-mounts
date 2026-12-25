using Sandbox.Npcs.Layers;
using Sandbox.Npcs;

namespace RuneScape;

public sealed class RuneScapeMount : BaseGameMount
{
	BaseFileSystem steam;
	internal HdMaterial Materials;
	internal HashSet<int> CombatSounds;
	internal WorldAtlas Atlas;
	// Index 5 and its name lookup are initialized once during mount. Region
	// workers only read these tables and open independent streams per group.
	internal Cache530 Maps;
	internal readonly Dictionary<int,(int Replace,bool Fence,bool Metal)> Doors = new();
	internal Floors Floors;
	internal readonly Dictionary<int,CatalogEntry> Objects = new();
	internal readonly Dictionary<(int,int),List<Placement>> Spawns = new();
	internal Dictionary<int,NpcDefinition> Npcs;
	internal Dictionary<int,int[]> RegionKeys;
	internal Cache530 Reader( bool music = false ) => new( steam,music );

	public override string Ident => "2009scape";
	public override string Title => "2009Scape";

	protected override void Initialize( InitializeContext context )
	{
		// s&box exposes its Steam installation through a read-only filesystem.
		steam = context.GetFileSystem( 590830 );
		IsInstalled = Cache530.Available( steam );
		if ( !IsInstalled ) Log.Warning( "Check cache and configs junctions under mounts/RuneScape/Assets/2009scape" );
	}

	protected override void Shutdown() => steam = null;

	protected override Task Mount( MountContext context )
	{
		if ( !IsInstalled ) return Task.CompletedTask;
		var reader = Maps = Reader();
		var models = reader.Table( 7 );
		Objects.Clear();
		Doors.Clear();
		using ( var stream = reader.Configs("door_configs") )
		using ( var doc = System.Text.Json.JsonDocument.Parse(stream) )
		foreach ( var row in doc.RootElement.EnumerateArray() )
		{
			int id = int.Parse(row.GetProperty("id").ToString());
			Doors[id] = (int.Parse(row.GetProperty("replaceId").ToString()),
				bool.Parse(row.GetProperty("fence").ToString()),bool.Parse(row.GetProperty("metal").ToString()));
		}
		Spawns.Clear();
		Floors = new Floors( reader );
		foreach ( var id in Floors.Sizes.Keys )
			context.Add(ResourceType.Texture,$"textures/{id:D5}.vtex",new CacheTexture(id));
		Atlas = new WorldAtlas(Reader(),Floors);
		Materials = new HdMaterial( reader,Floors );
		RegionKeys = RegionData.Keys( reader );
		var definitions = Npcs = NpcDefinition.Load( reader,Spawns );
		CombatSounds = definitions.Values.SelectMany(n=>n.Audio).Where(id=>id>0).ToHashSet();
		foreach ( var (name,coords) in WorldMap.Places )
			if ( reader.Region($"m{coords.X>>6}_{coords.Y>>6}") >= 0 )
				context.Add( ResourceType.Scene,$"maps/{WorldMap.Title(name)}.scene",new WorldMap(name,coords.X,coords.Y) );
		var sounds = new HashSet<int>();
		int items = 0;
		int props = 0, actors = 0, scenery = 0, weapons = 0, objectNpcs = 0;
		foreach ( var entry in CatalogEntry.Read( reader ).OrderBy(e=>e.Id) )
		{
			bool visible = entry.Models.Any( m => models.ContainsKey( m ) && (!Empty.Contains(m) || entry.Animation is >=0 and <65535 && !Marker(m)) );
			if ( visible ) context.Add( ResourceType.Model, entry.Model, new CacheModel( entry.Id, entry: entry ) );
			if ( visible && entry.Item && entry.Id==1381 )
			foreach ( var (title,maximum) in CombatSpellPrefab.All() )
			{
				var spell = new CombatSpellPrefab(title,$"mount://2009scape/{entry.Model}",maximum);
				spell.Tags.Add("weapon");
				context.Add(ResourceType.PrefabFile,$"entities/weapons/spells/{title.Replace(" ","_").ToLowerInvariant()}.prefab",spell);
				weapons++;
			}
			if ( entry.Item && !entry.Weapon )
			{
				if ( visible ) items++;
				continue;
			}
			if ( !entry.Item )
			{
				Objects.Add( entry.Id,entry );
				if ( entry.Animation is >=0 and <65535 && entry.Shapes != null )
					foreach ( var (shape,part) in entry.Shapes )
						if ( part != entry.Models[0] && models.ContainsKey(part) )
							context.Add(ResourceType.Model,entry.PlacedModel(shape),new CacheModel(entry.Id,entry:entry.Variant(part)));
				foreach ( int sound in entry.RandomSounds.Append(entry.Sound) )
					if ( sound >= 0 && reader.Table(4).ContainsKey(sound) && sounds.Add(sound) )
						context.Add( ResourceType.Sound,$"sounds/{sound:D5}.vsnd",new CacheSound(sound) );
			}
			if ( !visible && entry.Models.Length>0 && entry.Models.All(Empty.Contains) ) continue;
			var entity = new CatalogPrefab( entry, visible );
			entity.Tags.Add( entry.Weapon ? "weapon" : "item" );
			context.Add( ResourceType.PrefabFile, $"entities/{entry.Category}/{(entry.Weapon ? "weapon" : "object")}_{entry.Id:D5}.prefab", entity );
			if ( entry.Weapon ) weapons++; else scenery++;
		}
		foreach ( int id in models.Keys )
		{
			if ( Empty.Contains( id ) ) continue;
			context.Add( ResourceType.Model, $"models/parts/{id:D5}.vmdl", new CacheModel( id ) );
			props++;
		}
		foreach ( var definition in definitions.Values.OrderBy(n=>n.Id) )
		{
			if ( !definition.Models.Any( m => !Empty.Contains( m ) ) ) continue;
			context.Add( ResourceType.Model, definition.Model, new CacheModel( definition.Id, definition ) );
			if ( definition.ObjectNpc )
			{
				var item = new ObjectNpcPrefab( definition );
				item.Tags.Add( "item" );
				context.Add( ResourceType.PrefabFile, $"entities/object_npcs/npc_{definition.Prefab}.prefab", item );
				objectNpcs++;
				continue;
			}
			foreach ( int sound in definition.Audio )
			{
				if ( sound > 0 && reader.Table( 4 ).ContainsKey( sound ) && sounds.Add( sound ) )
					context.Add( ResourceType.Sound, $"sounds/{sound:D5}.vsnd", new CacheSound( sound ) );
			}
			var prefab = new NpcPrefab( definition );
			prefab.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/npcs/npc_{definition.Prefab}.prefab", prefab );
			actors++;
		}
		Log.Info( $"Loaded {definitions.Count} definitions: {actors} NPCs, {objectNpcs} object NPCs, {scenery} objects, {items} item models, {weapons} weapons and {props} props" );
		IsMounted = true;
		return Task.CompletedTask;
	}

	// Revision 530 placeholders with no visible triangles. Avoid decompressing
	// every mesh during startup just to identify the empty entries.
	internal static bool Marker(int model) => model is 596 or 9062;
	internal static readonly HashSet<int> Empty =
	[
		596, 1077, 1105, 2214, 2215, 4420, 4873, 6318, 6511, 6932, 7630, 9062, 9294, 11549, 11583, 14158, 14182,
		14774, 14775, 15553, 15554, 15555, 15556,
		16510, 17617, 18277, 18328, 18481, 18483, 18595,
		20063, 22160, 23856, 25362, 25363, 26699, 26844, 26876, 27749, 27841, 27917, 28002,
		28925, 29363, 33809, 41153, 41154, 41206, 42733, 42736, 45131
	];
}

internal sealed class NpcPrefab( NpcDefinition definition ) : ResourceLoader<RuneScapeMount>
{
	protected override object Load()
	{
		string model = $"mount://2009scape/{definition.Model}";
		string title = definition.Title;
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
			float height = definition.GoblinRig ? 48 * RuneNpc.Size : Math.Clamp( dimensions.z, 8, 512 );
			float radius = definition.GoblinRig ? 12 * RuneNpc.Size : Math.Clamp( Math.Min( dimensions.x, dimensions.y ) * 0.35f, 4, 128 );
			collider.Center = Vector3.Up * (height / 2);
			collider.Scale = new Vector3( radius * 2, radius * 2, height );
			var mover = root.AddComponent<Rigidbody>();
			mover.MassOverride = Math.Clamp( MathF.PI * radius * radius * height * 0.004f, 0.05f, 10000f );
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
			npc.DefinitionId = definition.Id;
			npc.Health = npc.MaxHealth = definition.Hp;
			npc.Faction = !definition.Attack ? Factions.Ally : definition.Aggressive ? Factions.Enemy : Factions.Citizen;
			npc.AttackInterval = definition.AttackTicks * 0.6f;
			npc.MaxHit = definition.MaxHit;
			npc.Audio = definition.Audio;
			npc.Attackable = definition.Attack;
			npc.Aggressive = definition.Attack && definition.Aggressive;
			npc.Mobile = definition.Mobile;
			npc.Roam = definition.Roam;
			npc.Swimmer = definition.Name is "Duck" or "Duckling" or "Drake" or "Swan";
			npc.Reach = 30 + radius;
			if ( !definition.Mobile ) mover.MotionEnabled = false;
			npc.EyeHeight = height * 0.83f;
			npc.Renderer = renderer;
			npc.Mover = mover;
		}
		return builder.Create();
	}
}

internal sealed class CacheTexture(int id) : ResourceLoader<RuneScapeMount>
{
	protected override object Load()
	{
		int size = Host.Floors.Sizes[id];
		return Texture.Create(size,size).WithData(new HdTexture(Host.Reader(),Host.Floors).Read(id)).WithMips().Finish();
	}
}
