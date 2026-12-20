using System.Text.Json;

namespace RuneScape;

public sealed class RegionMusic : Component
{
	[ConVar("rs.music_volume",ConVarFlags.Saved,Min=0,Max=1)]
	public static float Volume { get; set; } = 0.25f;
	readonly Dictionary<int,int> tracks = new();
	RuneScapeMount mount;
	Task<byte[]> rendering;
	SoundHandle sound;
	int current = -1, requested = -1;

	internal void Initialize( RuneScapeMount source )
	{
		if ( Application.IsHeadless ) return;
		mount = source;
		try
		{
			using var input = mount.Reader().Configs("music_regions");
			using var doc = JsonDocument.Parse(input);
			foreach ( var row in doc.RootElement.EnumerateArray() )
				tracks[int.Parse(row.GetProperty("region").ToString())] = int.Parse(row.GetProperty("id").ToString());
		}
		catch ( Exception e ) { Log.Warning(e.Message); }
	}

	protected override void OnUpdate()
	{
		if ( mount == null || !Scene.Camera.IsValid() ) return;
		var (x,y) = RegionStream.Region(Scene.Camera.WorldPosition);
		int id = tracks.GetValueOrDefault(x*256+y,-1);
		if ( sound.IsValid() ) sound.Volume = Volume;
		if ( rendering != null )
		{
			if ( !rendering.IsCompleted ) return;
			var task = rendering;
			rendering = null;
			if ( task.IsFaulted ) Log.Warning($"Music {requested}: {task.Exception.GetBaseException().Message}");
			if ( id == requested )
			{
				current = id;
				if ( task.IsCompletedSuccessfully && task.Result.Length > 0 )
				{
					var file = SoundFile.FromPcm($"2009scape/music/{id}.vsnd",task.Result,
						new SoundFile.PcmOptions { Channels = 1, Rate = Song530.Rate, LoopStart = 0 });
					sound = Sound.PlayFile(file);
					if ( sound.IsValid() ) { sound.ListenLocal = true; sound.Volume = Volume; }
				}
			}
		}
		if ( id == current ) return;
		if ( sound.IsValid() ) sound.Stop();
		current = -1;
		if ( id < 0 || Volume <= 0 ) return;
		requested = id;
		rendering = Render(id);
	}

	async Task<byte[]> Render( int id )
	{
		var song = await GameTask.RunInThreadAsync(() => new Song530(mount.Reader(true),id));
		foreach ( var (number,sample) in song.Samples )
		{
			if ( sample.Pcm != null ) continue;
			var sound = SoundFile.FromOgg($"2009scape/instruments/{number}.vsnd",sample.Ogg);
			sample.Pcm = await sound.GetSamplesAsync();
		}
		return await GameTask.RunInThreadAsync(song.Render);
	}

	protected override void OnDisabled()
	{
		if ( sound.IsValid() ) sound.Stop();
		current = -1;
	}
}
