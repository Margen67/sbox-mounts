using RuneScape;
using System.Buffers.Binary;

var cache = new Cache530(new BaseFileSystem(args[0]));
bool export = args[1]=="export";
void Write(int index,int group) => File.WriteAllBytes($"{index}-{group}",cache.Group(index,group));
if ( export ) Write(14,0);
foreach ( int id in args.Skip(2).Select(int.Parse) )
{
	if ( id<0 )
	{
		if ( export ) { Write(4,-id); continue; }
		var expected = File.ReadAllBytes($"ref{id}");
		var actual = CacheSound.Synthesize(cache.Group(4,-id),true);
		int errors = 0;
		for ( int i=0; i<expected.Length; i++ )
			if ( (sbyte)expected[i] != BitConverter.ToInt16(actual,i*2)/220 ) errors++;
		Console.WriteLine($"Sound {-id}: {errors} mismatches in {expected.Length} samples");
		if ( expected.Length*2!=actual.Length || errors>expected.Length/100 ) Environment.ExitCode=1;
		continue;
	}
	var song = new Song530(cache,id);
	if ( export )
	{
		Write(6,id);
		var patches = (Dictionary<int,Instrument530>)typeof(Song530).GetField("patches",
			System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(song);
		foreach ( int key in patches.Keys ) Write(15,key);
		foreach ( int sample in song.Samples.Keys ) Write((sample&1)==0 ? 4 : 14,sample>>2);
		continue;
	}
	foreach ( var (key,sound) in song.Samples )
		sound.Pcm = File.ReadAllBytes($"sample{key}").Select(b=>(short)((sbyte)b*256)).ToArray();
	var reference = File.ReadAllBytes($"ref{id}");
	var rendered = song.Render();
	// Compare 50 ms RMS windows, independent of master gain and minor phase differences.
	double dot=0, left=0, right=0;
	for ( int start=0; start<reference.Length/4; start+=1102 )
	{
		double a=0,b=0;
		for ( int i=start; i<Math.Min(start+1102,reference.Length/4); i++ )
		{
			double x=BinaryPrimitives.ReadInt32BigEndian(reference.AsSpan(i*4));
			double y=BitConverter.ToInt16(rendered,i*2);
			a+=x*x; b+=y*y;
		}
		dot+=Math.Sqrt(a*b); left+=a; right+=b;
	}
	double score=dot/Math.Sqrt(left*right);
	Console.WriteLine($"Track {id}: 30s RMS cosine {score:F5}");
	if ( !(score>=0.95) ) Environment.ExitCode=1;
}

sealed class BaseFileSystem(string path)
{
	public Stream OpenRead(string name) => File.OpenRead(Path.Combine(path,Path.GetFileName(name)));
	public bool FileExists(string name) => File.Exists(Path.Combine(path,Path.GetFileName(name)));
}
