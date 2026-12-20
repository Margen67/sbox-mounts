namespace RuneScape;

// Index 6 stores MIDI event types and delta-coded operands in separate streams.
internal sealed class Song530
{
	public const int Rate = 22050;
	readonly List<(int Key,int Start,int End,int Level,int Patch,int Volume,int Channel)> voices = new();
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
					voices.Add((k&127,voice.Start,(int)position,voice.Level,voice.Patch,voice.Volume,k/128));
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

	// Construct a stream-only SF2 from the notes this track uses. No external
	// General MIDI bank is required, including for the percussion channel.
	MeltySynth.SoundFont Bank(Dictionary<int,int> programs)
	{
		using var stream = new MemoryStream();
		using var w = new BinaryWriter(stream);
		void Tag(string tag) => w.Write(System.Text.Encoding.ASCII.GetBytes(tag));
		void Name(string name) => Tag(name.PadRight(20,'\0'));
		void Word(int n) => w.Write((ushort)n);
		void Pair(int a,int b) { Word(a); Word(b); }
		void Chunk(string tag,Action body)
		{
			Tag(tag);
			long marker = stream.Position;
			w.Write(0);
			body();
			long end = stream.Position;
			stream.Position = marker;
			w.Write((int)(end-marker-4));
			stream.Position = end;
		}
		var zones = voices.Select(v => (v.Patch,v.Key)).Distinct()
			.Where(z => patches.ContainsKey(z.Patch))
			.Select(z => (z.Patch,z.Key,Number:patches[z.Patch].Sample[z.Key]))
			.Where(z => Samples.GetValueOrDefault(z.Number)?.Pcm?.Length > 2)
			.OrderBy(z => z.Patch).ThenBy(z => z.Key).ToArray();
		if ( zones.Length == 0 ) return null;
		var instruments = zones.GroupBy(z => z.Patch).ToArray();
		var waves = zones.Select(z => z.Number).Distinct().ToArray();
		var starts = new Dictionary<int,int>();
		var loops = new Dictionary<int,(int Start,int End)>();
		Chunk("RIFF",() =>
		{
			Tag("sfbk");
			Chunk("LIST",() =>
			{
				Tag("INFO");
				Chunk("ifil",()=>Pair(2,1));
				Chunk("INAM",()=>Name("Revision 530"));
			});
			Chunk("LIST",() =>
			{
				Tag("sdta");
				Chunk("smpl",() =>
				{
					long start = stream.Position;
					foreach ( int n in waves )
					{
						var wave = Samples[n];
						starts[n] = (int)((stream.Position-start)/2);
						bool loop = (n&2)!=0 && wave.Start >= 0 && wave.Start < wave.End && wave.End <= wave.Pcm.Length;
						int end = loop ? wave.End : wave.Pcm.Length;
						for ( int i=0; i<end; i++ ) w.Write(wave.Pcm[i]);
						if ( loop && wave.PingPong )
							for ( int i=end-1; i>=wave.Start; i-- ) w.Write(wave.Pcm[i]);
						loops[n] = (loop ? wave.Start : 0,(int)((stream.Position-start)/2)-starts[n]);
						w.Write(new byte[92]);
					}
				});
			});
			Chunk("LIST",() =>
			{
				Tag("pdta");
				int count = instruments.Length;
				Chunk("phdr",() =>
				{
					for ( int i=0; i<=count; i++ )
					{
						Name(i==count ? "EOP" : $"Patch {instruments[i].Key}");
						if ( i<count ) programs[instruments[i].Key] = i%128;
						Pair(i%128,i<count && instruments[i].Key >= 128 ? 128 : 0);
						Word(i); w.Write(new byte[12]);
					}
				});
				Chunk("pbag",()=> { for ( int i=0; i<=count; i++ ) Pair(i,0); });
				Chunk("pmod",()=>w.Write(new byte[10]));
				Chunk("pgen",()=> { for ( int i=0; i<count; i++ ) Pair(41,i); Pair(0,0); });
				Chunk("inst",() =>
				{
					int index = 0;
					foreach ( var inst in instruments ) { Name($"Instrument {index}"); Word(index); index += inst.Count(); }
					Name("EOI"); Word(index);
				});
				Chunk("ibag",()=> { for ( int i=0; i<=zones.Length; i++ ) Pair(i*7,0); });
				Chunk("imod",()=>w.Write(new byte[10]));
				Chunk("igen",() =>
				{
					foreach ( var (id,key,n) in zones )
					{
						var patch = patches[id];
						double pitch = patch.Pitch[key]/256.0;
						double gain = Math.Max(0.001,patch.Level[key]*patch.Gain/4096.0);
						var release = patch.Shapes[key].Release;
						double seconds = release.Length > 1 ? Math.Max(0.01,release[^2]/50.0) : 0.2;
						Pair(43,key*257);
						Pair(58,(int)pitch);
						Pair(52,(int)Math.Round(((int)pitch-pitch)*100));
						Pair(38,(int)(1200*Math.Log2(seconds)));
						Pair(48,(int)Math.Max(0,-200*Math.Log10(gain)));
						Pair(54,(n&2)==0 ? 0 : 1);
						Pair(53,Array.IndexOf(waves,n));
					}
					Pair(0,0);
				});
				Chunk("shdr",() =>
				{
					foreach ( int n in waves )
					{
						int start = starts[n], end = start+loops[n].End;
						Name($"Sample {n}");
						w.Write(start); w.Write(end); w.Write(start+loops[n].Start); w.Write(end);
						w.Write((int)Samples[n].Rate); Word(60); Pair(0,1);
					}
					Name("EOS"); w.Write(new byte[26]);
				});
			});
		});
		stream.Position = 0;
		return new MeltySynth.SoundFont(stream);
	}

	public byte[] Render()
	{
		if ( length <= 0 ) return [];
		var programs = new Dictionary<int,int>();
		var bank = Bank(programs);
		if ( bank == null ) return [];
		var synth = new MeltySynth.Synthesizer(bank,Rate);
		var mix = new float[length];
		var right = new float[length];
		int cursor = 0;
		void Advance(int frame)
		{
			synth.Render(mix.AsSpan(cursor,frame-cursor),right.AsSpan(cursor,frame-cursor));
			cursor = frame;
		}
		var events = new List<(int Frame,int Channel,int Key,int Program,int Velocity)>();
		foreach ( var v in voices )
		{
			if ( v.Start >= v.End || !programs.TryGetValue(v.Patch,out int program) ) continue;
			events.Add((v.Start,v.Channel,v.Key,program,Math.Clamp(v.Level*v.Volume/100,1,127)));
			events.Add((v.End,v.Channel,v.Key,program,0));
		}
		foreach ( var e in events.OrderBy(e => e.Frame).ThenBy(e => e.Velocity) )
		{
			Advance(e.Frame);
			if ( e.Velocity == 0 ) synth.NoteOff(e.Channel,e.Key);
			else
			{
				synth.ProcessMidiMessage(e.Channel,0xC0,e.Program,0);
				synth.NoteOn(e.Channel,e.Key,e.Velocity);
			}
		}
		Advance(length);
		for ( int i=0; i<length; i++ ) mix[i] += right[i];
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
