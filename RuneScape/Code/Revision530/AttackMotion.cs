namespace RuneScape;

internal sealed class AttackMotion
{
	readonly int[] ticks;
	readonly Rotation[][] rotations;
	public readonly float Duration;

	public AttackMotion(RuneScapeMount mount,int sequence)
	{
		var rig = new CacheRig(mount.Reader(),mount.Npcs[1]);
		rig.Read(0);
		if ( !rig.Human ) throw new InvalidDataException("Missing humanoid rig");
		int[] parts = [9,rig.Parts.FindIndex(p=>p.Parent==9),10,rig.Parts.FindIndex(p=>p.Parent==10)];
		if ( parts.Contains(-1) ) throw new InvalidDataException("Missing forearm");
		var clip = rig.Sequence(sequence,false);
		ticks = clip.Durations;
		Duration = ticks.Sum()*0.02f;
		rotations = new Rotation[ticks.Length][];
		for ( int i=0; i<ticks.Length; i++ )
		{
			rotations[i] = new Rotation[4];
			for ( int j=0; j<4; j++ )
			{
				var pose = Rotation.Identity;
				for ( int k=parts[j]; k>=0; k=rig.Parts[k].Parent ) pose = clip.Poses[i][k].Rotation*pose;
				rotations[i][j] = pose;
			}
		}
	}

	Rotation Delta(float seconds,int part,float amount = 1)
	{
		if ( seconds>=Duration ) return Rotation.Identity;
		float time=seconds*50;
		int i=0;
		while ( i<ticks.Length && time>=ticks[i] ) time-=ticks[i++];
		if ( i>=ticks.Length ) return Rotation.Identity;
		float fraction = CacheModel.Interpolate ? time/Math.Max(1,ticks[i]) : 0;
		float weight = CacheModel.Interpolate ? Math.Clamp(Math.Min(seconds,Duration-seconds)*16,0,1) : 1;
		var pose = Rotation.Lerp(rotations[i][part],rotations[Math.Min(i+1,ticks.Length-1)][part],fraction);
		return Rotation.Lerp(Rotation.Identity,pose*rotations[0][part].Inverse,weight*amount);
	}

	// Only cache keys drive the swing. Rebuild the chain from the human arm lengths
	// each sample, never accumulating prior frame or camera transforms.
	static readonly string[][] Fingers = new[]{"index","middle","ring","pinky"}
		.Select(name=>Enumerable.Range(0,3).Select(i=>$"finger_{name}_{i}_R").ToArray()).ToArray();

	public static void View(SkinnedModelRenderer target,AttackMotion clip,float seconds,float testBend=0)
	{
		if ( !target.TryGetBoneTransformAnimation("arm_upper_R",out var upper) ||
			!target.TryGetBoneTransformAnimation("arm_lower_R",out var lower) ||
			!target.TryGetBoneTransformAnimation("hand_R",out var hand) ||
			!target.TryGetBoneTransformAnimation("hold_R",out var grip) ) return;
		var root = target.WorldTransform;
		if ( target.TryGetBoneTransformAnimation("clavicle_L",out var hidden) )
		{
			hidden.Scale = Vector3.One*0.001f;
			target.SetBoneTransform("clavicle_L",root.ToLocal(hidden));
		}
		var a = clip?.Delta(seconds,2,0.32f) ?? Rotation.Identity;
		var b = clip?.Delta(seconds,3,0.44f) ?? Rotation.Identity;
		var bend = Rotation.FromPitch(-testBend);
		Vector3 first = root.Rotation*(a*new Vector3(0.65f,-0.25f,-0.72f).Normal);
		Vector3 second = root.Rotation*(bend*b*new Vector3(0.88f,0.1f,0.46f).Normal);
		var elbow = upper.Position + first*upper.Position.Distance(lower.Position);
		var wrist = elbow + second*lower.Position.Distance(hand.Position);
		upper.Rotation = Rotation.FromToRotation(lower.Position-upper.Position,first)*upper.Rotation;
		lower.Rotation = Rotation.FromToRotation(hand.Position-lower.Position,second)*lower.Rotation;
		var socket = root.Rotation*bend*b*Rotation.FromPitch(14)*Rotation.FromYaw(76);
		var turn = socket*grip.Rotation.Inverse;
		foreach ( var finger in Fingers )
		{
			var origin = hand.Position;
			var point = wrist;
			var delta = turn;
			for ( int i=0; i<finger.Length; i++ )
			{
				if ( !target.TryGetBoneTransformAnimation(finger[i],out var bone) ) break;
				point += delta*(bone.Position-origin);
				origin = bone.Position;
				delta = socket*Rotation.FromYaw(i==0 ? 48 : i==1 ? 106 : 142)*grip.Rotation.Inverse;
				bone.Position = point;
				bone.Rotation = delta*bone.Rotation;
				target.SetBoneTransform(finger[i],root.ToLocal(bone));
			}
		}
		hand.Rotation = turn*hand.Rotation;
		lower.Position = elbow;
		hand.Position = wrist;
		target.SetBoneTransform("arm_upper_R",root.ToLocal(upper));
		target.SetBoneTransform("arm_lower_R",root.ToLocal(lower));
		target.SetBoneTransform("hand_R",root.ToLocal(hand));
	}

	public void Apply(SkinnedModelRenderer target,float seconds)
	{
		if ( !target.IsValid() || seconds>=Duration ) return;
		var basis = target.WorldRotation;
		Rotation Relative(int part) => basis*Delta(seconds,part,0.7f)*basis.Inverse;

		void Arm(string upper,string lower,string hand,int index)
		{
			if ( !target.TryGetBoneTransformAnimation(upper,out var shoulder) ||
				!target.TryGetBoneTransformAnimation(lower,out var elbow) ||
				!target.TryGetBoneTransformAnimation(hand,out var wrist) ) return;
			var arm = Relative(index);
			var forearm = Relative(index+1);
			// Rebuild the chain with the destination rig's own segment lengths.
			var bend = shoulder.Position + arm*(elbow.Position-shoulder.Position);
			wrist.Position = bend + forearm*(wrist.Position-elbow.Position);
			elbow.Position = bend;
			shoulder.Rotation = arm*shoulder.Rotation;
			elbow.Rotation = forearm*elbow.Rotation;
			wrist.Rotation = forearm*wrist.Rotation;
			var root = target.WorldTransform;
			target.SetBoneTransform(upper,root.ToLocal(shoulder));
			target.SetBoneTransform(lower,root.ToLocal(elbow));
			target.SetBoneTransform(hand,root.ToLocal(wrist));
		}
		Arm("arm_upper_L","arm_lower_L","hand_L",0);
		Arm("arm_upper_R","arm_lower_R","hand_R",2);
	}
}
