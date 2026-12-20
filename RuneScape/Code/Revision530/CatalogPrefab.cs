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
	GameObject viewMesh, grip, hands;

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		if ( WorldModel.IsValid() || Application.IsHeadless || !HolderRenderer.IsValid() ) return;
		var hand = HolderRenderer.GetBoneObject( HoldBone ) ?? HolderRenderer.GameObject;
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
			viewMesh = mesh = new GameObject( go, true, "Held mesh" );
			mesh.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		}
		var renderer = mesh.AddComponent<ModelRenderer>();
		renderer.Model = Pickup.Model;
		if ( firstPerson )
		{
			go.Flags |= GameObjectFlags.Absolute;
			go.Tags.Add( "firstperson", "viewmodel" );
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
			var arms = new GameObject( go,true,"First person hands" ).AddComponent<SkinnedModelRenderer>();
			hands = arms.GameObject;
			arms.Model = Model.Load( "weapons/shared/first_person/v_first_person_arms_human.vmdl" );
			arms.RenderOptions.Game = false;
			arms.RenderOptions.Overlay = true;
			arms.UseAnimGraph = false;
			arms.Sequence.Name = "Punching_Pose";
			arms.PlaybackRate = 0;
			arms.CreateBoneObjects = true;
			arms.LocalPosition = new Vector3(8,0,-3);
			grip = arms.GetBoneObject("hold_R");
		}
		mesh.LocalPosition = -Pickup.Model.Bounds.Center;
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
		var hit = BulletTrace( AimRay, 80, 4 ).UseHitboxes().Run();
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
		if ( Pickup.IsValid() ) Pickup.Enabled = !IsHeld;
		if ( !Pickup.IsValid() || !IsHeld ) return;
		swung = Math.Min( swung + Time.Delta, motion?.Duration ?? 0.42f );
		float swing = MathF.Sin( Math.Clamp( swung / 0.42f, 0, 1 ) * MathF.PI );
		var pose = Spell>=0 ? Rotation.FromPitch(-45*swing)*Rotation.FromRoll(20*swing) :
			Ranged>0 ? Rotation.FromPitch(-12*swing) : Rotation.FromPitch(swing*65)*Rotation.FromYaw(-swing*30);
		var shift = new Vector3((Ranged>0 ? -6 : 5)*swing,0,3*swing);
		if ( motion != null )
		{
			var sample = motion.Sample(swung);
			pose = sample.Rotation;
			shift = sample.Position;
		}
		if ( hands.IsValid() ) hands.LocalTransform = new Transform(new Vector3(8,0,-3)+shift,pose);
		var offset = pose * -Pickup.Model.Bounds.Center;
		if ( WorldModel.IsValid() )
		{
			WorldModel.LocalRotation = pose;
			WorldModel.LocalPosition = shift+offset;
		}
		if ( viewMesh.IsValid() )
		{
			var hand = grip.IsValid() ? viewMesh.Parent.WorldTransform.PointToLocal(grip.WorldPosition) : new Vector3(19,-3,-7);
			var position = hand + offset;
			viewMesh.LocalTransform = new Transform( position, pose );
		}
	}
}
