namespace RuneScape;

// Index 6 stores MIDI event types and delta-coded operands in separate streams.
internal sealed class Song530
{
	public const int Rate = 22050;
	readonly List<(int Key,int Start,int End,int Level,int Patch,int Volume,int Channel)> voices = new();
	readonly Dictionary<int,Instrument530> patches = new();
	internal readonly Dictionary<int,Sample530> Samples = new();
	readonly int length;
	readonly List<(int Frame,int Bend,int Mod,int Level,int Expression)>[] automation =
		Enumerable.Range(0,16).Select(_ => new List<(int,int,int,int,int)> { (0,8192,0,12800,16383) }).ToArray();

	public Song530( Cache530 cache,int id )
	{
		var bytes = cache.Group(6,id);
		var footer = new Buffer530(bytes,bytes.Length-3);
		int tracks = footer.Byte(), division = footer.Short();
		var input = new Buffer530(bytes);
		var counts = new int[16];
		int events = 0, tempos = 0;
		for ( int t = 0; t < tracks; t++ )
		while ( true )
		{
			int code = input.Byte();
			events++;
			if ( code == 7 ) break;
			if ( code == 23 ) tempos++;
			else counts[code&15]++;
		}
		int[] ticks = new int[events];
		for ( int i = 0; i < events; i++ )
		{
			int b;
			do { b = input.Byte(); ticks[i] = checked(ticks[i]*128+(b&127)); } while ( b >= 128 );
		}
		var controls = new int[counts[2]];
		var sizes = new int[128];
		int ctrl = 0;
		for ( int i = 0; i < controls.Length; i++ )
		{
			ctrl = (ctrl+input.Byte())&127;
			controls[i] = ctrl;
			sizes[ctrl]++;
		}
		var switches = input.Take(sizes[64]+sizes[65]+sizes[120]+sizes[121]+sizes[123]);
		input.Skip(counts[4]+counts[5]);
		var high = input.Take(counts[3]);
		var modulation = input.Take(sizes[1]);
		var volumes = input.Take(sizes[7]);
		input.Skip(sizes[10]);
		var notes = input.Take(counts[0]+counts[1]+counts[5]);
		var strengths = input.Take(counts[0]);
		int other = controls.Count(c => c is not (0 or 32 or 1 or 33 or 7 or 39 or 10 or 42 or 99 or 98 or 101 or 100 or 64 or 65 or 120 or 121 or 123));
		var misc = input.Take(other);
		input.Skip(counts[1]+sizes[33]+sizes[39]+sizes[42]);
		var programs = input.Take(counts[6]+sizes[0]+sizes[32]);
		var low = input.Take(counts[3]);
		int wheel = 0, pitch = 0, mod = 0, extra = 0;
		int program = 0, control = 0, volume = 0, toggle = 0;
		var values = new int[128];
		var tempo = new Buffer530(bytes,bytes.Length-3-tempos*3);
		var timeline = new List<(int Tick,int Key,int Value)>();
		int time = 0, channel = 0, key = 0, velocity = 0, note = 0, on = 0;
		for ( int i = 0; i < events; i++ )
		{
			time = checked(time+ticks[i]);
			int code = bytes[i];
			if ( code == 7 ) { timeline.Add((time,-1,0)); time = 0; continue; }
			if ( code == 23 ) { timeline.Add((time,-1,tempo.Byte()*65536+tempo.Short())); continue; }
			channel ^= code>>4;
			int kind = code&15;
			if ( kind == 3 )
			{
				pitch = (pitch+(sbyte)low[wheel]+((sbyte)high[wheel]<<7))&16383;
				wheel++;
				timeline.Add((time,2064+channel*128+127,pitch));
			}
			if ( kind == 6 ) timeline.Add((time,2048+channel,programs[program++]));
			if ( kind == 2 )
			{
				int c = controls[control++];
				int value = c switch
				{
					0 or 32 => programs[program++],
					1 => modulation[mod++],
					7 => volumes[volume++],
					64 or 65 or 120 or 121 or 123 => switches[toggle++],
					10 or 33 or 39 or 42 or 99 or 98 or 101 or 100 => 0,
					_ => misc[extra++]
				};
				values[c] = (values[c]+value)&127;
				if ( c is 0 or 32 or 7 or 64 or 1 or 11 ) timeline.Add((time,2064+channel*128+c,values[c]));
			}
			if ( kind is not (0 or 1 or 5) ) continue;
			key = (key+notes[note++])&127;
			if ( kind == 5 ) continue;
			if ( kind == 0 ) velocity = (velocity+strengths[on++])&127;
			timeline.Add((time,channel*128+key,kind == 0 ? velocity : 0));
		}

		var active = new Dictionary<int,(int Start,int Level,int Patch,int Volume)>();
		var sustained = new HashSet<int>();
		var pedal = new bool[16];
		var patchesByChannel = new int[16];
		var banks = new int[16];
		banks[9] = patchesByChannel[9] = 128;
		var levels = Enumerable.Repeat(100,16).ToArray();
		double position = 0, micros = 500000;
		int last = 0;
		foreach ( var e in timeline.OrderBy(e => e.Tick) )
		{
			position += (e.Tick-last)*micros*Rate/(division*1000000.0);
			if ( !double.IsFinite(position) || position > Rate*900 ) throw new InvalidDataException("Invalid song duration");
			last = e.Tick;
			if ( e.Key < 0 ) { if ( e.Value > 0 ) micros = e.Value; continue; }
			void Finish( int k )
			{
				if ( active.Remove(k,out var voice) )
					voices.Add((k&127,voice.Start,(int)position,voice.Level,voice.Patch,voice.Volume,k/128));
				sustained.Remove(k);
			}
			if ( e.Key >= 2064 )
			{
				int ch = (e.Key-2064)/128;
				int cc = (e.Key-2064)&127;
				if ( cc is 127 or 1 or 7 or 11 )
				{
					var state = automation[ch][^1];
					state.Frame = (int)position;
					if ( cc == 127 ) state.Bend = e.Value;
					if ( cc == 1 ) state.Mod = e.Value;
					if ( cc == 7 ) state.Level = e.Value<<7;
					if ( cc == 11 ) state.Expression = e.Value<<7;
					automation[ch].Add(state);
				}
				switch ( cc )
				{
					case 0: banks[ch] = (banks[ch]&16383)+(e.Value<<14); break;
					case 32: banks[ch] = (banks[ch]&~16256)+(e.Value<<7); break;
					case 7: levels[ch] = e.Value; break;
					case 64:
						pedal[ch] = e.Value >= 64;
						if ( !pedal[ch] )
							foreach ( int k in sustained.Where(k => k/128 == ch).ToArray() ) Finish(k);
						break;
				}
				continue;
			}
			if ( e.Key >= 2048 )
			{
				int ch = e.Key-2048;
				patchesByChannel[ch] = banks[ch]+e.Value;
				continue;
			}
			int part = e.Key/128;
			if ( e.Value == 0 && pedal[part] ) { sustained.Add(e.Key); continue; }
			Finish(e.Key);
			if ( e.Value > 0 ) active[e.Key] = ((int)position,e.Value,patchesByChannel[part],levels[part]);
		}
		foreach ( var (k,v) in active ) voices.Add((k&127,v.Start,(int)position,v.Level,v.Patch,v.Volume,k/128));
		length = (int)position;
		var setup = cache.Group(14,0);
		foreach ( var v in voices )
		{
			if ( !cache.Table(15).ContainsKey(v.Patch) ) continue;
			if ( !patches.TryGetValue(v.Patch,out var patch) )
				patches[v.Patch] = patch = new Instrument530(cache.Group(15,v.Patch));
			int sample = patch.Sample[v.Key];
			if ( sample < 0 || Samples.ContainsKey(sample) ) continue;
			Samples[sample] = (sample&1) == 0 ? new Sample530(cache.Group(4,sample>>2)) :
				new Sample530(setup,cache.Group(14,sample>>2));
		}
	}

	// MidiPcmStream advances envelopes at 100 Hz. Sample positions use eight fractional bits.
	public byte[] Render()
	{
		if ( length <= 0 ) return [];
		var mix = new float[length];
		const int block = Rate/100;
		foreach ( var v in voices )
		{
			int key = v.Key;
			if ( !patches.TryGetValue(v.Patch,out var patch) ||
				!Samples.TryGetValue(patch.Sample[key],out var sound) || sound.Pcm is not { Length: >0 } pcm ) continue;
			var shape = patch.Shapes[key];
			int start = Math.Clamp(sound.Start,0,pcm.Length)<<8;
			int end = Math.Clamp(sound.End,0,pcm.Length)<<8;
			bool loop = (patch.Sample[key]&2)!=0 && end>start;
			int gain = (patch.Level[key]*v.Level*v.Level*patch.Gain+1024)>>11;
			double factor = (key-60)/768.0;
			int Step(int rate) => (int)(128*Math.Pow(2,rate*factor)+0.5);
			int sustain = Step(shape.SustainRate), attack = Step(shape.AttackRate), release = Step(shape.ReleaseRate);
			var controls = automation[v.Channel];
			int cursor = 0, direction = 1, control = 0, age = 0, released = 0;
			double previous = 0;
			for ( int frame=v.Start; frame<length; frame+=block,age++ )
			{
				while ( control+1<controls.Count && controls[control+1].Frame<=frame ) control++;
				var state = controls[control];
				int pitch = (key<<8)-patch.Pitch[key]+((state.Bend-8192)>>4);
				int depth = shape.Depth*4;
				if ( age<shape.Delay*2 ) depth = depth*age/(shape.Delay*2);
				pitch += (int)((depth+state.Mod)*Math.Sin((age*shape.Speed&511)*Math.PI/256));
				int step = Math.Max(1,(int)(sound.Rate*256.0/Rate*Math.Pow(2,pitch/3072.0)+0.5));
				int volume = (state.Level*state.Expression+4096)>>13;
				volume = (volume*volume+16384)>>15;
				double target = ((gain*volume+16384)>>15)*Math.Pow(0.5,age*(double)sustain*shape.Decay/51200)
					*Instrument530.Envelope.Value(shape.Attack,age*attack/256.0);
				if ( frame>=v.End )
				{
					released += release;
					target *= shape.Release.Length == 0 ? 0 : Instrument530.Envelope.Value(shape.Release,released/256.0);
				}
				if ( age == 0 ) previous = target;
				for ( int i=0; i<block && frame+i<length; i++ )
				{
					if ( loop )
					{
						while ( cursor>=end || cursor<start && direction<0 )
						{
							if ( !sound.PingPong ) { cursor = start+(cursor-start)%(end-start); break; }
							cursor = 2*(direction>0 ? end : start)-1-cursor;
							direction = -direction;
						}
					}
					if ( cursor<0 || cursor>>8>=pcm.Length ) break;
					int index = cursor>>8;
					int next = loop && index+1==end>>8 ? (sound.PingPong ? index : start>>8) : Math.Min(index+1,pcm.Length-1);
					float sample = pcm[index]+(pcm[next]-pcm[index])*(cursor&255)/256f;
					mix[frame+i] += sample*(float)(previous+(target-previous)*i/block);
					cursor += direction*step;
				}
				previous = target;
				if ( !loop && cursor>>8>=pcm.Length || released>0 && target==0 ) break;
			}
		}
		float peak = Math.Max(0.001f,Math.Max(mix.Max(),-mix.Min()));
		var output = new byte[mix.Length*2];
		for ( int i = 0; i < mix.Length; i++ )
		{
			short value = (short)(28000*mix[i]/peak);
			output[2*i] = (byte)value;
			output[2*i+1] = (byte)(value>>8);
		}
		return output;
	}
}
