namespace RuneScape;

internal sealed class ObjectNpcPrefab( NpcDefinition npc ) : ResourceLoader<RuneScapeMount>
{
	protected override object Load() => CatalogPrefab.Create( Path, npc.Title, "Object NPCs",
		$"mount://2009scape/{npc.Model}", false, animated: true, id: npc.Id, npc: true );
}

internal sealed class CatalogPrefab( CatalogEntry entry, bool visible ) : ResourceLoader<RuneScapeMount>
{
	protected override object Load() => Create( Path, entry.Title, entry.Weapon ? "Weapons" : "Objects",
		visible ? $"mount://2009scape/{entry.Model}" : null, entry.Weapon, entry.Melee, entry.AttackTicks, entry.Animation is >= 0 and < 65535,entry.Id,ranged:entry.RangedMax,sequence:entry.AttackSequence );

	internal static PrefabFile Create( string path, string title, string group, string model, bool weapon, bool melee = false, int ticks = 0, bool animated = false,int id = -1,bool npc = false,int ranged = 0,int spell = -1,int sequence = 0 )
	{
		var builder = new PrefabBuilder().WithName( path )
			.WithMetadata( "Title", title ).WithMetadata( "Group", group );
		if ( model != null ) builder.WithMetadata( "PreviewModel", model );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title );
			var identity = root.AddComponent<CacheIdentity>();
			identity.Id = id;
			identity.ObjectNpc = npc;
			root.NetworkMode = NetworkMode.Object;
			root.Tags.Add( weapon ? "weapon" : "removable" );
			// Some scenery records are intentionally invisible. Keep their
			// identity without inventing a mesh or an invisible obstacle.
			if ( model != null )
			{
				ModelRenderer renderer = animated ? root.AddComponent<SkinnedModelRenderer>() : root.AddComponent<ModelRenderer>();
				renderer.Model = Model.Load( model );
				if ( renderer is SkinnedModelRenderer skin )
				{
					skin.UseAnimGraph = false;
					skin.Sequence.Name = "idle";
					skin.Sequence.Looping = true;
				}
				if ( weapon )
				{
					var item = root.AddComponent<TestWeapon>();
					item.Pickup = renderer;
					item.DisplayName = title;
					item.UsesAmmo = item.UsesClips = false;
					item.DeployTime = 0.25f;
					item.Melee = melee;
					item.Ranged = ranged;
					item.Spell = spell;
					item.SequenceId = sequence;
					item.PrimaryDelay = ticks > 0 ? ticks * 0.6f : 0.6f;
					item.AttackDamageTags = [spell >= 0 ? "magic" : ranged>0 ? "ranged" : "melee"];
				}
				else
				{
					var collider = root.AddComponent<ModelCollider>();
					collider.Model = renderer.Model;
					collider.Static = false;
					root.AddComponent<Rigidbody>();
				}
			}
		}
		return builder.Create();
	}
}

public sealed class CacheIdentity : Component
{
	[Property] public int Id { get; set; }
	[Property] public bool ObjectNpc { get; set; }

	protected override void OnStart()
	{
		if ( !GetComponent<ModelCollider>().IsValid() || Sandbox.Mounting.Directory.Get("2009scape") is not RuneScapeMount mount ) return;
		CatalogEntry entry = null;
		NpcDefinition npc = null;
		if ( ObjectNpc )
		{
			if ( !mount.Npcs.TryGetValue(Id,out npc) ) return;
		}
		else if ( !mount.Objects.TryGetValue(Id,out entry) ) return;
		var rig = new CacheRig(mount.Reader(),npc,entry);
		rig.Read(0);
		CacheModel.MakeMesh(rig,mount.Floors).ExtraContacts(GameObject);
	}
}

public sealed class TestWeapon : BaseCombatWeapon
{
	[Property] public ModelRenderer Pickup { get; set; }
	[Property] public int Ranged { get; set; }
	[Property] public int Spell { get; set; } = -1;
	[Property] public bool Melee { get; set; }
	[Property] public int SequenceId { get; set; }
	AttackMotion motion;
	bool attempted;
	float swung = float.MaxValue;
	SkinnedModelRenderer arms;
	SkinnedModelRenderer posedBody;
	bool posing;
	Vector3? socket;

	Vector3 FindSocket()
	{
		// The equipped mesh is authored around a gap in the bind-pose fist.
		float unit = WorldTerrain.Unit;
		var center = new Vector3(0,-32,84)*unit;
		var points = Pickup.Model.GetVertices().Select(v=>v.Position)
			.Where(p=>Math.Abs(p.x)<16*unit && Math.Abs(p.y-center.y)<6*unit && Math.Abs(p.z-center.z)<7*unit)
			.Distinct().OrderBy(p=>p.x).ToArray();
		float widest = 5*unit;
		for ( int i=1; i<points.Length; i++ )
		{
			float low = points[i-1].x, high = points[i].x;
			if ( low>0 || high<0 || high-low<=widest ) continue;
			widest = high-low;
			var rim = points.Where(p=>p.x==low || p.x==high).ToArray();
			center = BBox.FromPoints(rim).Center;
		}
		return center;
	}

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		if ( WorldModel.IsValid() || Application.IsHeadless || !HolderRenderer.IsValid() ) return;
		var hand = HolderRenderer.GetBoneObject("hold_R") ?? HolderRenderer.GetBoneObject(HoldBone);
		if ( !hand.IsValid() ) return;
		WorldModel = MakeModel( hand, false );
	}

	protected override void CreateViewModel()
	{
		if ( IsProxy || Holder is not PlayerController || ViewModel.IsValid() ) return;
		ViewModel = MakeModel( GameObject, true );
	}

	GameObject MakeModel( GameObject parent, bool firstPerson )
	{
		var go = new GameObject( parent, false, DisplayName );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var mesh = go;
		if ( firstPerson )
		{
			mesh = new GameObject( go, true, "Held mesh" );
			mesh.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		}
		var renderer = mesh.AddComponent<ModelRenderer>();
		renderer.Model = Pickup.Model;
		if ( firstPerson )
		{
			go.Flags |= GameObjectFlags.Absolute;
			go.Tags.Add( "firstperson", "viewmodel" );
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
			arms = new GameObject( go,true,"First person hands" ).AddComponent<SkinnedModelRenderer>();
			arms.Model = Model.Load( "weapons/shared/first_person/v_first_person_arms_human.vmdl" );
			arms.RenderType = ModelRenderer.ShadowRenderType.Off;
			arms.RenderOptions.Game = false;
			arms.RenderOptions.Overlay = true;
			arms.UseAnimGraph = false;
			arms.Sequence.Name = "bindPose";
			arms.PlaybackRate = 0;
			arms.CreateBoneObjects = true;
			arms.LocalPosition = new Vector3(3,-0.5f,0);
			var grip = arms.GetBoneObject("hold_R");
			if ( grip.IsValid() ) mesh.SetParent(grip,false);
		}
		// The finger row follows local Z on hold_R. Native handles run along X.
		mesh.LocalRotation = Rotation.FromPitch(-90);
		float scale = firstPerson && Melee ? 0.64f : 1;
		mesh.LocalScale = Vector3.One*scale;
		mesh.LocalPosition = mesh.LocalRotation * -(socket ??= FindSocket()) * scale;
		if ( firstPerson ) mesh.LocalPosition += new Vector3(-1.5f,0,-0.3f);
		go.Enabled = true;
		return go;
	}

	public override void PrimaryAttack()
	{
		if ( Ranged>0 || Spell>=0 )
		{
			Swing();
			var target = BulletTrace(AimRay,WorldTerrain.TileSize*(Spell>=0 ? 10 : 7),3).UseHitboxes().Run();
			int damage = Game.Random.Next((Spell>=0 ? Spell : Ranged)+1);
			if ( target.Hit && damage>0 ) ShootBullet(target,damage*10,0);
			return;
		}
		if ( !Melee ) return;
		Swing();
		var trace = BulletTrace(AimRay,80,0).UseHitboxes();
		var hit = trace.Run();
		if ( !hit.Hit ) hit = trace.Radius(4).Run();
		ShootEffects(new ShotEffect(hit.HitPosition,hit.Hit,hit.Normal,hit.GameObject,hit.Surface));
		if ( hit.Hit ) ShootBullet( hit, 10, 0 );
	}

	[Rpc.Broadcast]
	void Swing()
	{
		swung = 0;
		if ( attempted || SequenceId<=0 || Application.IsHeadless ) return;
		attempted = true;
		if ( Sandbox.Mounting.Directory.Get("2009scape") is not RuneScapeMount mount ) return;
		try { motion = new AttackMotion(mount,SequenceId); }
		catch (Exception ex) { if ( RegionStream.Debugging ) Log.Warning($"Attack {SequenceId}: {ex.Message}"); }
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Pickup.IsValid() && Pickup.Enabled == IsHeld ) Pickup.Enabled = !IsHeld;
		if ( IsHeld && arms.IsValid() ) AttackMotion.View(arms,motion,swung);
		if ( !Pickup.IsValid() || !IsHeld || motion == null || swung>=motion.Duration )
		{
			ReleasePose();
			return;
		}
		if ( posedBody != HolderRenderer ) ReleasePose();
		posedBody = HolderRenderer;
		posing = true;
		motion.Apply(HolderRenderer,swung);
		swung += Time.Delta;
	}

	void ReleasePose()
	{
		if ( !posing ) return;
		if ( posedBody.IsValid() ) posedBody.ClearPhysicsBones();
		posedBody = null;
		posing = false;
	}

	protected override void OnDisabled()
	{
		ReleasePose();
		base.OnDisabled();
	}
}
