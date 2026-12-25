namespace RuneScape;

internal sealed partial class HdBatch
{
	HdBatch passable;
	Dictionary<SurfaceRules.Hazard,HdBatch> hazards;

	// ModelBuilder only simulates convex shapes. Build one hull per
	// collision material from that material's enabled faces on movable props.
	public void Physics(ModelBuilder model)
	{
		var groups = new Dictionary<byte,HashSet<Vector3>>();
		foreach ( var (id,list) in buffers )
		for ( int i=0; i<list.Count; i+=3 )
		{
			var rule = faceSurfaces.GetValueOrDefault((id,i));
			if ( rule.Solid is 0 or 2 ) continue;
			byte slot = rule.Surface ?? 0;
			if ( !groups.TryGetValue(slot,out var points) ) groups[slot] = points = new();
			for ( int j=0; j<3; j++ ) points.Add(list[i+j].Position);
		}
		foreach ( var (slot,points) in groups )
		{
			var vertices = points.ToList();
			if ( vertices.Count<3 ) continue;
			var normal = Vector3.Cross(vertices[1]-vertices[0],vertices[2]-vertices[0]).Normal;
			if ( normal.IsNearlyZero() )
				foreach ( var v in vertices )
				{
					normal = Vector3.Cross(vertices[1]-vertices[0],v-vertices[0]).Normal;
					if ( !normal.IsNearlyZero() ) break;
				}
			if ( normal.IsNearlyZero() ) continue;
			if ( vertices.All(p=>Math.Abs(Vector3.Dot(normal,p-vertices[0]))<0.001f) )
				vertices.AddRange(points.Select(p=>p-normal*0.05f));
			model.WithSurface(SurfaceRules.Names[slot]);
			model.AddCollisionHull(vertices);
		}
	}

	public void ExtraContacts(GameObject parent)
	{
		foreach ( var (key,rule) in faceSurfaces )
		{
			if ( rule.Solid != 2 && rule.Damage is not { Amount: >0 } ) continue;
			var list = buffers[key.Material];
			int i = key.Start;
			Contact(list[i].Position,list[i+1].Position,list[i+2].Position,rule,false,0);
		}
		passable?.Cook();
		if ( hazards != null ) foreach ( var group in hazards.Values ) group.Cook();
		AttachContacts(parent);
	}

	public void Contact(Vector3 a,Vector3 b,Vector3 c,SurfaceRules.Rule rule,bool solid,byte surface)
	{
		if ( rule.Damage is { Amount: > 0 } hazard )
		{
			hazards ??= new();
			if ( !hazards.TryGetValue(hazard,out var trigger) ) hazards[hazard] = trigger = new();
			trigger.Collision(a,b,c);
			trigger.Collision(c,b,a);
		}
		if ( rule.Solid == 0 || !solid && rule.Solid == null ) return;
		var target = rule.Solid == 2 ? passable ??= new() : this;
		target.Collision(a,b,c,rule.Surface ?? surface);
	}

	public void AttachContacts(GameObject parent)
	{
		if ( passable?.CollisionModel != null )
		{
			var go = new GameObject(parent,true,"Passable");
			go.Tags.Add("rs_passable");
			go.AddComponent<ModelCollider>().Model = passable.CollisionModel;
		}
		if ( hazards == null || !Networking.IsHost ) return;
		foreach ( var (rule,mesh) in hazards )
		{
			if ( mesh.CollisionModel == null ) continue;
			var go = new GameObject(parent,true,rule.Type);
			go.Tags.Add("trigger");
			var collider = go.AddComponent<ModelCollider>();
			collider.IsTrigger = true;
			collider.Model = mesh.CollisionModel;
			go.AddComponent<ContactDamage>().Setup(rule,collider);
		}
	}
}

public sealed class ContactDamage : Component, Component.ITriggerListener
{
	SurfaceRules.Hazard hazard;
	Collider trigger;
	internal void Setup(SurfaceRules.Hazard rule,Collider collider) => (hazard,trigger) = (rule,collider);

	void ITriggerListener.OnTriggerEnter(Collider other) => Touch(other);

	protected override void OnFixedUpdate()
	{
		if ( !trigger.IsValid() ) return;
		if ( trigger.Touching.Any() ) foreach ( var other in trigger.Touching.ToArray() ) Touch(other);
	}

	void Touch(Collider other)
	{
		if ( !other.IsValid() || other.IsTrigger || !Networking.IsHost || hazard.Amount <= 0 ) return;
		var target = other.GameObject.GetComponentInParent<IDamageable>();
		if ( target is not Component owner || !owner.IsValid() || owner is RuneNpc || owner.GameObject.GetComponentInParent<RuneNpc>().IsValid() ) return;
		var cooldown = owner.GameObject.GetOrAddComponent<ContactCooldown>();
		if ( !cooldown.Ready(hazard) ) return;
		var info = new DamageInfo { Attacker = GameObject, Weapon = GameObject, Origin = WorldPosition,
			Position = owner.WorldPosition, Damage = hazard.Amount };
		info.Tags.Add(hazard.Type.Replace("Damage","").ToLowerInvariant());
		if ( hazard.Type=="FireDamage" ) info.Tags.Add("burn");
		target.OnDamage(info);
	}
}

public sealed class ContactCooldown : Component
{
	readonly Dictionary<SurfaceRules.Hazard,float> next = new();
	internal bool Ready(SurfaceRules.Hazard rule)
	{
		if ( next.TryGetValue(rule,out float until) && Time.Now < until ) return false;
		next[rule] = Time.Now + rule.Interval;
		return true;
	}
}
