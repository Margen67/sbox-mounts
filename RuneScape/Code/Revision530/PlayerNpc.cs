namespace RuneScape;

// Keep the controller, hitboxes and animation graph on the original player.
public sealed class PlayerNpc : Component
{
	SkinnedModelRenderer driver, avatar;
	readonly List<SkinnedModelRenderer> hidden = new();
	readonly List<(string Name,int Parent,Vector3 Bind,string Source,Transform Reference)> joints = new();
	Transform[] pose;
	bool walking, canWalk;
	float footHeight;

	[ConCmd("rs.pnpc")]
	public static void Change(string id = "")
	{
		var player = Game.ActiveScene?.GetAllComponents<PlayerController>().FirstOrDefault(p=>p.Active && !p.IsProxy);
		if ( !player.IsValid() || !player.Renderer.IsValid() ) { Log.Warning("No local player model."); return; }
		var previous = player.GetComponent<PlayerNpc>();
		if ( string.Equals(id,"off",StringComparison.OrdinalIgnoreCase) )
		{
			if ( previous.IsValid() ) previous.Remove();
			return;
		}
		if ( !int.TryParse(id,out var number) || Sandbox.Mounting.Directory.Get("2009scape") is not RuneScapeMount mount ||
			mount.Npcs == null || !mount.Npcs.TryGetValue(number,out var npc) || npc.ObjectNpc )
		{
			Log.Warning("Usage: rs.pnpc <NPC ID|off>. Choose an actor from the mounted NPC list.");
			return;
		}
		var model = Model.Load($"mount://2009scape/{npc.Model}");
		if ( model == null || model.IsError ) { Log.Warning($"Missing NPC model {number}"); return; }
		var rig = new CacheRig(mount.Reader(),npc);
		rig.Read(number);
		if ( previous.IsValid() ) previous.Remove();
		player.GameObject.AddComponent<PlayerNpc>().Setup(player.Renderer,model,rig);
	}

	void Setup(SkinnedModelRenderer body,Model model,CacheRig rig)
	{
		driver = body;
		var go = new GameObject(body.GameObject,true,"RuneScape player");
		go.NetworkMode = NetworkMode.Never;
		go.LocalTransform = global::Transform.Zero;
		avatar = go.AddComponent<SkinnedModelRenderer>();
		avatar.Model = model;
		avatar.UseAnimGraph = false;
		if ( rig.Human || rig.Bodies == 13 )
		{
			// Cache left/right labels use the opposite lateral axis to Human.
			string[] names = ["pelvis","spine_2","head","leg_upper_R","leg_lower_R","ankle_R","leg_upper_L","leg_lower_L","ankle_L",
				"arm_upper_R","arm_upper_L","arm_lower_R","arm_lower_L"];
			if ( !rig.Human ) names = [..names[..9],"arm_upper_R","arm_lower_R","arm_upper_L","arm_lower_L"];
			for ( int i=0; i<rig.Parts.Count; i++ )
			{
				var part = rig.Parts[i];
				string source = i<rig.Bodies ? names[i] : null;
				if ( rig.Human && i==11 && part.Parent==10 ) source="arm_lower_L";
				var bone = source==null ? null : body.Model.Bones.AllBones.FirstOrDefault(b=>b.Name==source);
				joints.Add(($"part{i}",part.Parent,rig.Center(part.Pivot),bone?.Name,bone?.LocalTransform ?? global::Transform.Zero));
			}
			pose = new Transform[joints.Count];
			footHeight = Math.Min(joints[5].Bind.z,joints[8].Bind.z);
			// Human's arms start spread out. Align the two bind poses before
			// applying the animated rotation, or both hands cross the abdomen.
			for ( int i=3; i<rig.Bodies; i++ )
			{
				var j = joints[i];
				if ( j.Source==null || i is 5 or 8 ) continue;
				var end = (i<9 ? (i is 3 or 6 ? "leg_lower_" : "ankle_") :
					j.Source.StartsWith("arm_upper") ? "arm_lower_" : "hand_") + j.Source[^1];
				var tip = body.Model.Bones.AllBones.FirstOrDefault(b=>b.Name==end);
				if ( tip==null ) continue;
				int child = rig.Parts.FindIndex(part=>part.Parent==i);
				var from = child>=0 && child<rig.Bodies ? joints[child].Bind-j.Bind : Vector3.Down;
				var to = tip.LocalTransform.Position-j.Reference.Position;
				var axis = Vector3.Cross(from,to);
				if ( axis.IsNearlyZero() ) continue;
				var align = Rotation.FromAxis(axis.Normal,Vector3.GetAngle(from,to));
				j.Reference.Rotation = align.Inverse*j.Reference.Rotation;
				joints[i] = j;
			}
			avatar.PlaybackRate = 0;
		}
		else
		{
			canWalk = model.AnimationNames.Contains("walk");
			if ( model.AnimationNames.Contains("idle") ) avatar.Sequence.Name="idle";
		}
		Hide(body);
		foreach ( var cloth in body.GameObject.GetComponentsInChildren<SkinnedModelRenderer>() )
			if ( cloth!=body && cloth!=avatar && (cloth.BoneMergeTarget==body || cloth.GameObject.Tags.Has("clothing")) ) Hide(cloth);
	}

	void Hide(SkinnedModelRenderer renderer)
	{
		if ( renderer.SceneObject?.RenderingEnabled != true ) return;
		hidden.Add(renderer);
		renderer.SceneObject.RenderingEnabled = false;
	}

	protected override void OnPreRender()
	{
		if ( !driver.IsValid() || !avatar.IsValid() ) { Destroy(); return; }
		if ( pose == null )
		{
			bool move = GetComponent<PlayerController>().Velocity.WithZ(0).Length > 5;
			if ( canWalk && walking!=move )
			{
				walking=move;
				avatar.Sequence.Name = move ? "walk" : "idle";
			}
			return;
		}
		// Use animated rotations relative to Human's bind pose. Rebuild each
		// branch from cache pivots so differing limb lengths never stretch it.
		var root = driver.WorldTransform;
		var animator = driver.BoneMergeTarget.IsValid() ? driver.BoneMergeTarget : driver;
		for ( int i=0; i<pose.Length; i++ )
		{
			var (name,parent,bind,source,rest) = joints[i];
			var joint = parent<0 ? new Transform(bind) : pose[parent].ToWorld(new Transform(bind-joints[parent].Bind));
			if ( source!=null && animator.TryGetBoneTransformAnimation(source,out var world) )
			{
				var local = root.ToLocal(world);
				joint.Rotation = local.Rotation * rest.Rotation.Inverse;
				if ( parent<0 ) joint.Position += (local.Position-rest.Position) * (bind.z/Math.Max(1,rest.Position.z));
			}
			pose[i]=joint;
		}
		var lift = Vector3.Up * Math.Max(0,footHeight-Math.Min(pose[5].Position.z,pose[8].Position.z));
		for ( int i=0; i<pose.Length; i++ )
		{
			pose[i].Position += lift;
			avatar.SetBoneTransform(joints[i].Name,pose[i]);
		}
	}

	void Remove()
	{
		Restore();
		Destroy();
	}

	protected override void OnDestroy() => Restore();

	void Restore()
	{
		foreach ( var r in hidden )
			if ( r.IsValid() && r.SceneObject!=null ) r.SceneObject.RenderingEnabled=true;
		hidden.Clear();
		if ( avatar.IsValid() ) avatar.GameObject.Destroy();
		avatar=null;
	}
}
