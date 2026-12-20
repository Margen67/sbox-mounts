namespace RuneScape;

// Index 6 stores MIDI event types and delta-coded operands in separate streams.
internal sealed class Song530
{
	public const int Rate = 22050;
	readonly List<(int Key,int Start,int End,int Level,int Patch,int Volume)> voices = new();
	readonly Dictionary<int,Instrument530> patches = new();
	internal readonly Dictionary<int,Sample530> Samples = new();
	readonly int length;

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
		input.Skip(counts[3]+counts[4]+counts[5]+sizes[1]);
		var volumes = input.Take(sizes[7]);
		input.Skip(sizes[10]);
		var notes = input.Take(counts[0]+counts[1]+counts[5]);
		var strengths = input.Take(counts[0]);
		int other = controls.Count(c => c is not (0 or 32 or 1 or 33 or 7 or 39 or 10 or 42 or 99 or 98 or 101 or 100 or 64 or 65 or 120 or 121 or 123));
		input.Skip(other+counts[1]+sizes[33]+sizes[39]+sizes[42]);
		var programs = input.Take(counts[6]+sizes[0]+sizes[32]);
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
			if ( kind == 6 ) timeline.Add((time,2048+channel,programs[program++]));
			if ( kind == 2 )
			{
				int c = controls[control++];
				int value = c switch
				{
					0 or 32 => programs[program++],
					7 => volumes[volume++],
					64 or 65 or 120 or 121 or 123 => switches[toggle++],
					_ => 0
				};
				values[c] = (values[c]+value)&127;
				if ( c is 0 or 32 or 7 or 64 ) timeline.Add((time,2064+channel*128+c,values[c]));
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
					voices.Add((k&127,voice.Start,(int)position,voice.Level,voice.Patch,voice.Volume));
				sustained.Remove(k);
			}
			if ( e.Key >= 2064 )
			{
				int ch = (e.Key-2064)/128;
				switch ( (e.Key-2064)&127 )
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

	public byte[] Render()
	{
		if ( length <= 0 ) return [];
		var mix = new float[length];
		foreach ( var v in voices )
		{
			if ( !patches.TryGetValue(v.Patch,out var patch) ) continue;
			int number = patch.Sample[v.Key];
			if ( !Samples.TryGetValue(number,out var sample) || sample.Pcm == null ) continue;
			var wave = sample.Pcm;
			double step = sample.Rate/(double)Rate*Math.Pow(2,(v.Key-patch.Pitch[v.Key]/256.0)/12);
			bool loop = (number&2) != 0 && sample.End > sample.Start && sample.End <= wave.Length;
			int end = loop ? sample.End : wave.Length;
			double gain = Math.Pow(v.Level*v.Volume/12700.0,2)*patch.Level[v.Key]*patch.Gain/4096.0;
			double cursor = 0;
			var shape = patch.Shapes[v.Key];
			double Speed( int rate ) => 50.0/Rate*Math.Pow(2,(v.Key-60)*rate/768.0);
			double attack = Speed(shape.AttackRate), decay = Speed(shape.SustainRate)*shape.Decay/200;
			double tail = Speed(shape.ReleaseRate);
			int release = shape.Release.Length > 0 ? (int)Math.Min(8*Rate,shape.Release[^2]/tail) : loop ? Rate/6 : Rate;
			double envelope = 0, slope = 0;
			double Level( int frame )
			{
				double level = Instrument530.Envelope.Value(shape.Attack,(frame-v.Start)*attack);
				if ( decay > 0 ) level *= Math.Pow(0.5,(frame-v.Start)*decay);
				if ( frame <= v.End ) return level;
				return level*(shape.Release.Length > 0 ? Instrument530.Envelope.Value(shape.Release,(frame-v.End)*tail)
					: Math.Max(0,1-(frame-v.End)/(double)release));
			}
			for ( int i = v.Start; i < Math.Min(length,v.End+release); i++ )
			{
				if ( cursor >= end )
				{
					if ( !loop ) break;
					if ( sample.PingPong ) { step = -step; cursor = 2*end-cursor-1; }
					else cursor -= end-sample.Start;
				}
				if ( step < 0 && cursor < sample.Start ) { cursor = 2*sample.Start-cursor; step = -step; }
				int j = (int)cursor;
				if ( (uint)j >= wave.Length ) break;
				double value = wave[j]+(wave[Math.Min(j+1,wave.Length-1)]-wave[j])*(cursor-j);
				if ( (i-v.Start)%110 == 0 )
				{
					envelope = Level(i);
					slope = (Level(i+110)-envelope)/110;
				}
				mix[i] += (float)(gain*envelope*value/32768);
				envelope += slope;
				cursor += step;
			}
		}
		float peak = Math.Max(0.001f,Math.Max(mix.Max(),-mix.Min()));
		var pcm = new byte[mix.Length*2];
		for ( int i = 0; i < mix.Length; i++ )
		{
			short value = (short)(28000*mix[i]/peak);
			pcm[2*i] = (byte)value;
			pcm[2*i+1] = (byte)(value>>8);
		}
		return pcm;
	}
}
