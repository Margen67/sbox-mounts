namespace RuneScape;

internal sealed partial class CacheRig
{
	readonly List<int> FaceGroups = new();
	readonly HashSet<int> unsupported = new();
	Dictionary<(int Group,byte Alpha),int> rows;
	public Material OpacityMaterial { get; private set; }
	public int OpacityRow(int face) => rows?.GetValueOrDefault((FaceGroups[face],Alpha[face]),-1) ?? -1;

	// Transform 5 addresses face groups, independently of the vertex skeleton.
	// The animated material uses the spare alpha byte as its lookup row.
	void BuildOpacity(int sequence,Dictionary<int,int[]> tracks,int[] ticks)
	{
		var keys = FaceGroups.Select((group,i)=>(Group:group,Alpha:Alpha[i]))
			.Where(k=>tracks.ContainsKey(k.Group)).Distinct().ToArray();
		int width = ticks.Sum();
		if ( keys.Length == 0 || width <= 0 ) return;
		if ( keys.Length > 256 || width > 16384 )
		{
			Log.Warning($"Sequence {sequence} opacity data exceeds texture limits ({width} x {keys.Length})");
			return;
		}
		var pixels = new byte[width*keys.Length*4];
		rows = new();
		foreach ( var key in keys )
		{
			int x = rows.Count*width;
			rows[key] = rows.Count;
			var offsets = tracks[key.Group];
			int Opacity(int i) => 255-Math.Clamp(key.Alpha+offsets[i],0,255);
			for ( int i=0; i<ticks.Length; i++ )
			{
				int a = Opacity(i), b = Opacity((i+1)%ticks.Length);
				for ( int j=0; j<ticks[i]; j++ )
					pixels[4*(x++)+3] = (byte)(CacheModel.Interpolate ? a+(b-a)*j/ticks[i] : a);
			}
		}
		var mat = Material.Create($"2009scape/opacity_{entry?.Id ?? npc.Id}_{sequence}_{(entry?.Models ?? npc.Models)[0]}.vmat","shaders/2009scape/shade.shader");
		mat.SetFeature("F_TRANSLUCENT",1);
		mat.SetFeature("F_ANIMATED_ALPHA",1);
		mat.Set("g_tRSOpacity",Texture.Create(width,keys.Length).WithData(pixels).Finish());
		mat.Set("g_vRSOpacity",new Vector2(width,CacheModel.Interpolate ? 1 : 0));
		OpacityMaterial = mat;
	}
}
