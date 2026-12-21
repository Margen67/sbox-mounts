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

	public void Apply(SkinnedModelRenderer target,float seconds)
	{
		if ( !target.IsValid() || seconds>=Duration ) return;
		float time=seconds*50;
		int i=0;
		while ( i<ticks.Length && time>=ticks[i] ) time-=ticks[i++];
		if ( i>=ticks.Length ) return;
		float fraction = CacheModel.Interpolate ? time/Math.Max(1,ticks[i]) : 0;
		float weight = CacheModel.Interpolate ? Math.Clamp(Math.Min(seconds,Duration-seconds)*16,0,1) : 1;
		var basis = target.WorldRotation;
		Rotation Delta(int part)
		{
			var pose = Rotation.Lerp(rotations[i][part],rotations[Math.Min(i+1,ticks.Length-1)][part],fraction);
			return basis*Rotation.Lerp(Rotation.Identity,pose*rotations[0][part].Inverse,weight)*basis.Inverse;
		}

		void Arm(string upper,string lower,string hand,int index)
		{
			if ( !target.TryGetBoneTransformAnimation(upper,out var shoulder) ||
				!target.TryGetBoneTransformAnimation(lower,out var elbow) ||
				!target.TryGetBoneTransformAnimation(hand,out var wrist) ) return;
			var arm = Delta(index);
			var forearm = Delta(index+1);
			// Rebuild the chain with the destination rig's own segment lengths.
			var bend = shoulder.Position + arm*(elbow.Position-shoulder.Position);
			wrist.Position = bend + forearm*(wrist.Position-elbow.Position);
			elbow.Position = bend;
			shoulder.Rotation = arm*shoulder.Rotation;
			elbow.Rotation = forearm*elbow.Rotation;
			wrist.Rotation = forearm*wrist.Rotation;
			target.SetBoneTransform(upper,shoulder);
			target.SetBoneTransform(lower,elbow);
			target.SetBoneTransform(hand,wrist);
		}
		Arm("arm_upper_L","arm_lower_L","hand_L",0);
		Arm("arm_upper_R","arm_lower_R","hand_R",2);
	}
}
