namespace RuneScape;

internal sealed class ObjectNpcPrefab( NpcDefinition npc ) : ResourceLoader<RuneScapeMount>
{
	protected override object Load() => CatalogPrefab.Create( Path, npc.Title, "Object NPCs",
		$"mount://2009scape/{npc.Model}", false );
}

internal sealed class CatalogPrefab( CatalogEntry entry, bool visible ) : ResourceLoader<RuneScapeMount>
{
	protected override object Load() => Create( Path, entry.Title, entry.Weapon ? "Weapons" : "Objects",
		visible ? $"mount://2009scape/{entry.Model}" : null, entry.Weapon );

	internal static PrefabFile Create( string path, string title, string group, string model, bool weapon )
	{
		var builder = new PrefabBuilder().WithName( path )
			.WithMetadata( "Title", title ).WithMetadata( "Group", group );
		if ( model != null ) builder.WithMetadata( "PreviewModel", model );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title );
			root.NetworkMode = NetworkMode.Object;
			root.Tags.Add( weapon ? "weapon" : "removable" );
			// Some scenery records are intentionally invisible. Keep their
			// identity without inventing a mesh or an invisible obstacle.
			if ( model != null )
			{
				var renderer = root.AddComponent<ModelRenderer>();
				renderer.Model = Model.Load( model );
				if ( weapon )
				{
					var item = root.AddComponent<TestWeapon>();
					item.Pickup = renderer;
					item.DisplayName = title;
					item.UsesAmmo = item.UsesClips = false;
					item.DeployTime = 0.25f;
					item.PrimaryDelay = 0.6f;
					item.AttackDamageTags = ["melee"];
				}
				else
				{
					var collider = root.AddComponent<ModelCollider>();
					collider.Model = renderer.Model;
					collider.Static = true;
				}
			}
		}
		return builder.Create();
	}
}

// A shared equip pose and swing for previewing the actual worn meshes.
// This test weapon does not implement RuneScape's attack styles.
public sealed class TestWeapon : BaseCombatWeapon
{
	[Property] public ModelRenderer Pickup { get; set; }
	float swung = 1;
	GameObject viewMesh;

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
		}
		mesh.LocalPosition = -Pickup.Model.Bounds.Center;
		go.Enabled = true;
		return go;
	}

	public override void PrimaryAttack()
	{
		Swing();
		var hit = BulletTrace( AimRay, 80, 4 ).UseHitboxes().Run();
		if ( hit.Hit ) ShootBullet( hit, 10, 0 );
	}

	[Rpc.Broadcast]
	void Swing() => swung = 0;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Pickup.IsValid() ) Pickup.Enabled = !IsHeld;
		if ( !Pickup.IsValid() || !IsHeld ) return;
		swung = Math.Min( swung + Time.Delta, 0.42f );
		float swing = MathF.Sin( Math.Clamp( swung / 0.42f, 0, 1 ) * MathF.PI );
		var pose = Rotation.FromPitch( swing * 65 ) * Rotation.FromYaw( -swing * 30 );
		var offset = pose * -Pickup.Model.Bounds.Center;
		if ( WorldModel.IsValid() )
		{
			WorldModel.LocalRotation = pose;
			WorldModel.LocalPosition = offset;
		}
		if ( viewMesh.IsValid() )
		{
			var position = new Vector3( 27 + 6 * swing, -11 + 7 * swing, -7 ) + offset;
			viewMesh.LocalTransform = new Transform( position, pose );
		}
	}
}
