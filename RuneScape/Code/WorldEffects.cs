namespace RuneScape;

public sealed class LightCycle : Component
{
	static readonly int[] Noise = HdTexture.LightNoise();
	PointLight light;
	Color color;
	int preset,phase;

	internal void Setup( PointLight point,int packed )
	{
		light = point;
		color = point.LightColor;
		preset = packed&31;
		phase = (packed&224)<<3;
	}

	protected override void OnUpdate()
	{
		if ( !light.IsValid() ) return;
		int speed = preset switch { 3 or 7 or 9 or 11 or 15 => 4096, 5 or 13 or 16 => 8192, _ => 2048 };
		int t = (phase+(int)(Time.Now*speed))&2047;
		int wave = preset switch
		{
			4 or 5 => (t>>10)<<11,
			>=6 and <=11 => Noise[t]>>1,
			12 or 13 => t,
			_ => 1024+(int)(1024*Math.Sin(t*Math.Tau/2048))
		};
		int amplitude = preset switch { 6 or 7 or 14 => 768, 8 or 9 => 1024, 10 or 11 or 15 => 512, 16 => 256, _ => 2048 };
		light.LightColor = color*((2048-amplitude+(wave*amplitude>>11))/2048f);
	}
}

public sealed class AreaSound : Component
{
	internal CatalogEntry Source;
	SoundHandle loop,random;
	TimeUntil next;
	bool started;
	SoundHandle Play( int id,float distance )
	{
		var file = SoundFile.Load( $"mount://2009scape/sounds/{id}.vsnd" );
		if ( !file.IsValid() ) return null;
		var sound = Sound.PlayFile(file);
		if ( sound.IsValid() )
		{
			sound.Position = WorldPosition;
			sound.Distance = distance;
		}
		return sound;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless || Source == null || !Scene.Camera.IsValid() ) return;
		float distance = (Source.Range+1)*WorldTerrain.TileSize;
		if ( WorldPosition.Distance(Scene.Camera.WorldPosition) > distance )
		{
			if ( started ) Stop();
			return;
		}
		if ( Source.Sound >= 0 && !loop.IsValid() ) loop = Play(Source.Sound,distance);
		if ( Source.RandomSounds.Length > 0 && (!started || next) )
		{
			if ( started && !random.IsValid() ) random = Play(Source.RandomSounds[Game.Random.Next(Source.RandomSounds.Length)],distance);
			next = 0.02f*Game.Random.Next(Source.DelayMin,Math.Max(Source.DelayMin+1,Source.DelayMax));
		}
		started = true;
	}

	void Stop()
	{
		if ( loop.IsValid() ) loop.Stop();
		if ( random.IsValid() ) random.Stop();
		started = false;
	}
	protected override void OnDisabled() => Stop();
}
