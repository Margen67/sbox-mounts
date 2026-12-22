using System.Text.Json;

namespace RuneScape;

public sealed class RegionMusic : Component
{
	readonly Dictionary<int,int> tracks = new();
	RuneScapeMount mount;
	Task<byte[]> rendering;
	SoundFile track;
	int current = -1, requested = -1;
	int lastRegion = -1, id = -1;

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
		if ( lastRegion != x*256+y )
		{
			lastRegion = x*256+y;
			id = tracks.GetValueOrDefault(lastRegion,-1);
		}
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
					track = SoundFile.FromPcm($"2009scape/music/{id:D5}.vsnd",task.Result,
						new SoundFile.PcmOptions { Channels = 1, Rate = Song530.Rate, LoopStart = 0 });
					Game.Music.Play(track,fade:0.5f,loop:true);
				}
			}
		}
		if ( id == current ) return;
		if ( track.IsValid() && Game.Music.Track == track ) Game.Music.Stop(0.5f);
		track = null;
		current = -1;
		if ( id < 0 ) return;
		requested = id;
		rendering = Render(id);
	}

	async Task<byte[]> Render( int id )
	{
		var song = await GameTask.RunInThreadAsync(() => new Song530(mount.Reader(true),id));
		foreach ( var (number,sample) in song.Samples )
		{
			if ( sample.Pcm != null ) continue;
			var sound = SoundFile.FromOgg($"2009scape/instruments/{number:D5}.vsnd",sample.Ogg);
			sample.Pcm = await sound.GetSamplesAsync();
		}
		return await GameTask.RunInThreadAsync(song.Render);
	}

	protected override void OnDisabled()
	{
		if ( track.IsValid() && Game.Music.Track == track ) Game.Music.Stop(0.5f);
		track = null;
		current = -1;
	}
}
