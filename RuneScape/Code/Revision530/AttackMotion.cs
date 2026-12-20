namespace RuneScape;

// Retarget the right forearm of the cache humanoid to a camera-relative grip.
internal sealed class AttackMotion
{
	readonly int[] ticks;
	readonly Transform[] poses;
	public readonly float Duration;
	public AttackMotion(RuneScapeMount mount,int sequence)
	{
		var rig = new CacheRig(mount.Reader(),mount.Npcs[1]);
		rig.Read(0);
		int wrist = rig.Parts.FindIndex(p=>p.Parent==10);
		if ( !rig.Human || wrist<0 ) throw new InvalidDataException("Missing right forearm");
		var clip = rig.Sequence(sequence,false);
		ticks = clip.Durations;
		Duration = ticks.Sum()*0.02f;
		poses = new Transform[ticks.Length];
		for(int i=0;i<ticks.Length;i++)
		{
			var frame=clip.Poses[i];
			var bone=frame[wrist];
			for(int j=rig.Parts[wrist].Parent;j>=0;j=rig.Parts[j].Parent)
				bone=frame[j].ToWorld(bone);
			poses[i]=new Transform(bone.Position+bone.Rotation*Vector3.Down*9,bone.Rotation);
		}
	}

	public Transform Sample(float seconds)
	{
		float time=seconds*50;
		int i=0;
		while (i<ticks.Length && time>=ticks[i]) time-=ticks[i++];
		if (i>=ticks.Length) return Transform.Zero;
		var next=i+1<ticks.Length ? poses[i+1] : poses[0];
		var sample=CacheModel.Interpolate ? Transform.Lerp(poses[i],next,time/Math.Max(1,ticks[i]),true) : poses[i];
		var delta=(sample.Position-poses[0].Position)*0.45f;
		var rotation=Rotation.Lerp(Rotation.Identity,sample.Rotation*poses[0].Rotation.Inverse,0.65f);
		return new Transform(delta.ClampLength(12),rotation);
	}
}
