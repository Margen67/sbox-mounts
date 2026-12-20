namespace RuneScape;

internal sealed class CacheSound
#if !RS_TEST
	( int id ) : ResourceLoader<RuneScapeMount>
#endif
{
	const int Rate = 22050;
	static readonly int[] Noise = MakeNoise();

	static int[] MakeNoise()
	{
		var table = new int[32768];
		long seed = 0x5deece66d;
		for ( int i = 0; i < table.Length; i++ )
		{
			seed = unchecked( seed * 0x5deece66d + 11 ) & ((1L << 48) - 1);
			table[i] = (int)(seed >> 16 & 2) - 1;
		}
		return table;
	}

	static int Wave( int kind, int phase, int amplitude ) => kind switch
	{
		1 => (phase & 32767) < 16384 ? amplitude : -amplitude,
		3 => ((phase & 32767) * amplitude >> 14) - amplitude,
		2 => (int)(Math.Sin( (phase & 32767) * Math.Tau / 32768 ) * 16384) * amplitude >> 14,
		4 => Noise[phase / 2607 & 32767] * amplitude,
		_ => throw new InvalidDataException( $"Unknown waveform {kind}" )
	};

	sealed class Envelope
	{
		public readonly int Kind, Start, End;
		readonly (int Time, int Value)[] points;
		int phase, end, value, step;

		public Envelope( Buffer530 r, bool segmentsOnly = false )
		{
			if ( !segmentsOnly )
			{
				Kind = r.Byte();
				Start = r.Int();
				End = r.Int();
			}
			points = new (int, int)[r.Byte()];
			for ( int i = 0; i < points.Length; i++ ) points[i] = (r.Short(), r.Short());
		}

		public int Next( int index, int count )
		{
			if ( index >= end )
			{
				value = points[phase].Value << 15;
				phase = Math.Min( phase + 1, points.Length - 1 );
				end = (int)((long)points[phase].Time * count >> 16);
				if ( end > index ) step = ((points[phase].Value << 15) - value) / (end - index);
			}
			int result = value >> 15;
			value += step;
			return result;
		}
	}

	sealed class Oscillator
	{
		public int Volume, Delay, Phase, Delta;
	}

	// Cascaded two-pole filter coefficients vary over the filter envelope.
	sealed class Filter
	{
		readonly int[] pairs;
		readonly int[,,] frequency = new int[2,2,4], attenuation = new int[2,2,4];
		readonly int[] gains;
		readonly Envelope curve;

		public Filter( Buffer530 r )
		{
			int value = r.Byte();
			pairs = [value >> 4, value & 15];
			if ( value == 0 ) return;
			gains = r.Shorts( 2 );
			int mask = r.Byte();
			for ( int end = 0; end < 2; end++ )
			for ( int side = 0; side < 2; side++ )
			for ( int i = 0; i < pairs[side]; i++ )
			{
				bool read = end == 0 || (mask & (1 << (side * 4 + i))) != 0;
				frequency[side,end,i] = read ? r.Short() : frequency[side,0,i];
				attenuation[side,end,i] = read ? r.Short() : attenuation[side,0,i];
			}
			if ( mask != 0 || gains[0] != gains[1] ) curve = new Envelope( r, true );
		}

		public void Apply( int[] samples )
		{
			int ahead = pairs[0] * 2, behind = pairs[1] * 2;
			if ( gains == null || samples.Length < ahead + behind ) return;
			var coeff = new int[2,8];
			var poly = new float[9];
			int gain = 0;
			int Next( int i ) => curve?.Next( i, samples.Length + 1 ) ?? i * 65535 / samples.Length;
			int value = Next( 0 );
			for ( int i = 0; i < samples.Length; i++ )
			{
				if ( i % 128 == 0 && i < samples.Length - ahead )
				{
					float t = value / 65536f;
					float scale = MathF.Pow( 0.1f, (gains[0] + t * (gains[1] - gains[0])) / 3276.8f );
					gain = (int)(scale * 65536);
					for ( int side = 0; side < 2; side++ )
					{
						Array.Clear( poly );
						poly[0] = side == 0 ? scale : 1;
						for ( int j = 0; j < pairs[side]; j++ )
						{
							float Interpolate( int[,,] data ) => data[side,0,j] + t * (data[side,1,j] - data[side,0,j]);
							float radius = 1 - MathF.Pow( 10, -Interpolate( attenuation ) / 13107.2f );
							float angle = 32.703197f * MathF.Pow( 2, Interpolate( frequency ) / 8192f ) * MathF.Tau / Rate;
							float a = -2 * radius * MathF.Cos( angle ), b = radius * radius;
							for ( int k = j * 2; k >= 0; k-- )
							{
								poly[k+2] += poly[k] * b;
								poly[k+1] += poly[k] * a;
							}
						}
						for ( int j = 0; j < pairs[side] * 2; j++ ) coeff[side,j] = (int)(poly[j+1] * 65536);
					}
				}
				int p = i + ahead;
				long sum = p < samples.Length ? (long)samples[p] * gain >> 16 : 0;
				for ( int j = Math.Max( 0, p - samples.Length ); j < ahead; j++ )
					sum += (long)samples[p-j-1] * coeff[0,j] >> 16;
				for ( int j = 0; j < Math.Min( i, behind ); j++ )
					sum -= (long)samples[i-j-1] * coeff[1,j] >> 16;
				samples[i] = (int)sum;
				value = Next( i + 1 );
			}
		}
	}

	static (int Offset, int[] Samples) Instrument( Buffer530 r )
	{
		var pitch = new Envelope( r );
		var volume = new Envelope( r );
		Envelope Optional()
		{
			if ( r.Peek != 0 ) return new Envelope( r );
			r.Skip( 1 );
			return null;
		}
		var mod = Optional();
		var strength = mod != null ? new Envelope( r ) : null;
		var tremolo = Optional();
		var depth = tremolo != null ? new Envelope( r ) : null;
		var release = Optional();
		var attack = release != null ? new Envelope( r ) : null;
		var oscillators = new List<Oscillator>();
		for ( int level = r.UnsignedSmart(); level > 0; level = r.UnsignedSmart() )
			oscillators.Add( new() { Volume = (level << 14) / 100, Delta = r.Smart(), Delay = r.UnsignedSmart() } );
		int echo = r.UnsignedSmart(), decay = r.UnsignedSmart();
		int duration = r.Short(), offset = r.Short();
		var filter = new Filter( r );
		int count = duration * Rate / 1000, silence = offset * Rate / 1000;
		var samples = new int[count];
		if ( duration < 10 ) return (silence, samples);
		double ratio = (double)count / duration;
		int PhaseStep( Envelope env, int i ) =>
			(int)((long)env.Next( i, count ) * (int)((env.End - env.Start) * 32.768 / ratio) >> 16) + (int)(env.Start * 32.768 / ratio);
		int phase = 0, volumePhase = 0, pitchStart = (int)(pitch.Start * 32.768 / ratio);
		foreach ( var osc in oscillators )
		{
			osc.Delay = (int)(osc.Delay * ratio);
			osc.Delta = (int)((pitch.End - pitch.Start) * 32.768 * Math.Pow( 2, osc.Delta / 120.0 ) / ratio);
		}
		for ( int i = 0; i < count; i++ )
		{
			int frequency = pitch.Next( i, count );
			int amplitude = volume.Next( i, count );
			if ( mod != null )
			{
				frequency += Wave( mod.Kind, phase, strength.Next( i, count ) ) >> 1;
				phase += PhaseStep( mod, i );
			}
			if ( tremolo != null )
			{
				amplitude = amplitude * ((Wave( tremolo.Kind, volumePhase, depth.Next( i, count ) ) >> 1) + 32768) >> 15;
				volumePhase += PhaseStep( tremolo, i );
			}
			foreach ( var osc in oscillators )
			{
				int j = i + osc.Delay;
				if ( j >= count ) continue;
				samples[j] += Wave( pitch.Kind, osc.Phase, amplitude * osc.Volume >> 15 );
				osc.Phase += (int)((long)frequency * osc.Delta >> 16) + pitchStart;
			}
		}
		if ( release != null )
		{
			bool muted = true;
			int clock = 0;
			for ( int i = 0; i < count; i++ )
			{
				int a = release.Next( i, count ), b = attack.Next( i, count );
				int threshold = release.Start + ((release.End - release.Start) * (muted ? a : b) >> 8);
				clock += 256;
				if ( clock >= threshold ) { clock = 0; muted = !muted; }
				if ( muted ) samples[i] = 0;
			}
		}
		if ( echo > 0 && decay > 0 )
		{
			int delay = (int)(echo * ratio);
			for ( int i = delay; i < count; i++ ) samples[i] += samples[i-delay] * decay / 100;
		}
		filter.Apply( samples );
		return (silence, samples);
	}

	internal static byte[] Synthesize( byte[] data,bool classic = false )
	{
		var r = new Buffer530( data );
		var mix = Array.Empty<double>();
		for ( int slot = 0; slot < 10; slot++ )
		{
			if ( r.Peek == 0 ) { r.Skip( 1 ); continue; }
			var (offset, samples) = Instrument( r );
			int size = offset+samples.Length;
			if ( size > mix.Length ) Array.Resize(ref mix,size);
			for ( int i = 0; i < samples.Length; i++ ) {
				// RT4 SynthSound mixes each oscillator into a signed byte.
				if ( classic ) mix[offset+i] = Math.Clamp(mix[offset+i]+(Math.Clamp(samples[i],-32768,32767)>>8),-128,127);
				else mix[offset+i] += samples[i];
			}
		}
		if ( r.Remaining != 4 ) throw new InvalidDataException( "Unexpected sound trailer" );
		if ( mix.Length == 0 ) return [];
		// Sum before quantization. Preserve headroom without hard clipping
		// individual instruments or boosting quiet background noise indefinitely.
		double gain = classic ? 220 : Math.Min(2,28500/Math.Max(1,Math.Max(mix.Max(),-mix.Min())));
		var pcm = new byte[mix.Length*2];
		for ( int i = 0; i < mix.Length; i++ )
		{
			short value = (short)(mix[i]*gain);
			pcm[2*i] = (byte)value;
			pcm[2*i+1] = (byte)(value>>8);
		}
		return pcm;
	}

	#if !RS_TEST
	protected override object Load() => SoundFile.FromPcm( Path, Synthesize( Host.Reader().Group( 4, id ),Host.CombatSounds.Contains(id) ),
		new SoundFile.PcmOptions { Channels = 1, Rate = Rate, LoopStart = -1 } );
#endif
}
