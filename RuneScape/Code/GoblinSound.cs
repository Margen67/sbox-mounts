namespace RuneScape;

// The goblin's three synthesized effects use one instrument with pitch
// modulation and no filter or echo. Reject unsupported instrument layouts.
internal sealed class GoblinSound( int id ) : ResourceLoader<RuneScapeMount>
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
		2 => (int)(Math.Sin( (phase & 32767) * Math.Tau / 32768 ) * 16384) * amplitude >> 14,
		4 => Noise[phase / 2607 & 32767] * amplitude,
		_ => throw new InvalidDataException( $"Unknown waveform {kind}" )
	};

	sealed class Envelope
	{
		public readonly int Kind, Start, End;
		readonly (int Time, int Value)[] points;
		int phase, end, value, step;

		public Envelope( Buffer530 r )
		{
			Kind = r.Byte();
			Start = r.Int();
			End = r.Int();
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

	internal static byte[] Synthesize( byte[] data )
	{
		var r = new Buffer530( data );
		var pitch = new Envelope( r );
		var volume = new Envelope( r );
		var mod = new Envelope( r );
		var strength = new Envelope( r );
		if ( r.Short() != 0 ) throw new InvalidDataException( "Unexpected envelopes" );
		var oscillators = new List<Oscillator>();
		for ( int level = r.Byte(); level > 0; level = r.Byte() )
			oscillators.Add( new() { Volume = (level << 14) / 100, Delta = r.Smart(), Delay = r.Byte() } );
		if ( r.Short() != 256 ) throw new InvalidDataException( "Unexpected echo" );
		int duration = r.Short(), offset = r.Short();
		while ( r.Remaining > 0 )
			if ( r.Byte() != 0 ) throw new InvalidDataException( "Additional instruments" );

		int count = duration * Rate / 1000, silence = offset * Rate / 1000;
		double ratio = (double)count / duration;
		int phase = 0, delta = (int)((mod.End - mod.Start) * 32.768 / ratio);
		int start = (int)(mod.Start * 32.768 / ratio), pitchStart = (int)(pitch.Start * 32.768 / ratio);
		foreach ( var osc in oscillators )
		{
			osc.Delay = (int)(osc.Delay * ratio);
			osc.Delta = (int)((pitch.End - pitch.Start) * 32.768 * Math.Pow( 2, osc.Delta / 120.0 ) / ratio);
		}
		var samples = new int[count];
		for ( int i = 0; i < count; i++ )
		{
			int frequency = pitch.Next( i, count ) + (Wave( mod.Kind, phase, strength.Next( i, count ) ) >> 1);
			int amplitude = volume.Next( i, count );
			phase += (int)((long)mod.Next( i, count ) * delta >> 16) + start;
			foreach ( var osc in oscillators )
			{
				int j = i + osc.Delay;
				if ( j >= count ) continue;
				samples[j] += Wave( pitch.Kind, osc.Phase, amplitude * osc.Volume >> 15 );
				osc.Phase += (int)((long)frequency * osc.Delta >> 16) + pitchStart;
			}
		}
		// Preserve the client's signed 8-bit samples in the mixer's 16-bit PCM format.
		var pcm = new byte[2 * (silence + count)];
		for ( int i = 0; i < count; i++ )
			pcm[2 * (silence + i) + 1] = unchecked( (byte)Math.Clamp( samples[i] >> 8, -128, 127 ) );
		return pcm;
	}

	protected override object Load() => SoundFile.FromPcm( Path, Synthesize( Host.Reader().Group( 4, id ) ),
		new SoundFile.PcmOptions { Channels = 1, Rate = Rate, LoopStart = -1 } );
}
