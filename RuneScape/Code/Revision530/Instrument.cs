namespace RuneScape;

// Index 15 uses separate run tables for key groups, panning, envelopes and samples.
internal sealed class Instrument530
{
	internal readonly int[] Pitch = new int[128], Sample = new int[128], Level = new int[128];
	internal readonly int Gain;
	internal readonly Envelope[] Shapes = new Envelope[128];

	internal sealed class Envelope
	{
		public byte[] Attack, Release;
		public int Speed, Depth, Delay, Decay, AttackRate, ReleaseRate, SustainRate;

		public static double Value( byte[] curve,double time )
		{
			if ( curve.Length == 0 ) return 1;
			for ( int i = 2; i < curve.Length; i += 2 )
			{
				if ( time >= curve[i] ) continue;
				double t = (time-curve[i-2])/(curve[i]-curve[i-2]);
				return (curve[i-1]*(1-t)+curve[i+1]*t)/64;
			}
			return curve[^1]/64.0;
		}
	}

	public Instrument530( byte[] bytes )
	{
		var r = new Buffer530(bytes);
		byte[] Runs()
		{
			var runs = new List<byte>();
			while ( r.Peek != 0 ) runs.Add((byte)r.Byte());
			r.Byte();
			return runs.ToArray();
		}
		r.Skip(Runs().Length+1);
		r.Skip(Runs().Length+1);
		var mapping = Runs();
		int states = mapping.Length == 0 ? 1 : 2;
		var map = new int[mapping.Length+1];
		if ( states == 2 ) map[1] = 1;
		for ( int i = 2; i < map.Length; i++ )
		{
			int n = r.Byte();
			map[i] = n == 0 ? states++ : n <= map[i-1] ? n-1 : n;
		}
		var shapes = new Envelope[states];
		for ( int i = 0; i < states; i++ )
		{
			int a = r.Byte(), b = r.Byte();
			shapes[i] = new Envelope { Attack = new byte[2*a], Release = new byte[b == 0 ? 0 : 2*b+2] };
			if ( b > 0 ) shapes[i].Release[1] = 64;
		}
		int volumeKeys = r.Byte(), panKeys = r.Byte();
		var runs = Runs();
		for ( int shift = 0; shift <= 8; shift += 8 )
		{
			int sum = 0;
			for ( int key = 0; key < 128; key++ )
			{
				sum += r.Byte();
				Pitch[key] = (Pitch[key]+(sum<<shift))&32767;
			}
		}
		int index = 0, remaining = 0, sample = 0;
		for ( int key = 0; key < 128; key++ )
		{
			if ( remaining == 0 )
			{
				remaining = index < runs.Length ? runs[index++] : -1;
				int b;
				sample = 0;
				do { b = r.Byte(); sample = checked(sample*128+(b&127)); } while ( b >= 128 );
			}
			Sample[key] = sample-1;
			remaining--;
		}
		index = remaining = 0;
		int level = 0;
		for ( int key = 0; key < 128; key++ )
		{
			if ( remaining == 0 )
			{
				remaining = index < runs.Length ? runs[index++] : -1;
				if ( Sample[key] >= 0 ) level = r.Byte()+1;
			}
			Level[key] = level;
			remaining--;
		}
		Gain = r.Byte()+1;
		index = remaining = 0;
		Envelope current = null;
		for ( int i = 0; i < 128; i++ )
		{
			if ( Sample[i] < 0 ) continue;
			if ( remaining == 0 )
			{
				current = shapes[map[index]];
				remaining = index < mapping.Length ? mapping[index++] : -1;
			}
			Shapes[i] = current;
			remaining--;
		}
		foreach ( var shape in shapes )
		{
			for ( int i = 1; i < shape.Attack.Length; i += 2 ) shape.Attack[i] = (byte)r.Byte();
			for ( int i = 3; i < shape.Release.Length-2; i += 2 ) shape.Release[i] = (byte)r.Byte();
		}
		var volumes = r.Take(volumeKeys);
		r.Skip(panKeys);
		void Times( byte[] curve )
		{
			for ( int i = 2; i < curve.Length; i += 2 ) curve[i] = (byte)(curve[i-2]+1+r.Byte());
		}
		foreach ( var shape in shapes ) Times(shape.Release);
		foreach ( var shape in shapes ) Times(shape.Attack);
		if ( volumeKeys > 0 )
		{
			var positions = new int[volumeKeys];
			positions[0] = r.Byte();
			for ( int i = 1; i < volumeKeys; i++ ) positions[i] = positions[i-1]+1+r.Byte();
			for ( int key = 0; key < 128; key++ )
			{
				int i = 0;
				while ( i+1 < volumeKeys && positions[i+1] <= key ) i++;
				double amount = volumes[i];
				if ( key > positions[i] && i+1 < volumeKeys )
					amount += (volumes[i+1]-amount)*(key-positions[i])/(positions[i+1]-positions[i]);
				Level[key] = (int)Math.Round(Level[key]*amount/64);
			}
		}
		r.Skip(panKeys);
		foreach ( var shape in shapes ) shape.Decay = r.Byte();
		foreach ( var shape in shapes )
		{
			if ( shape.Attack.Length > 0 ) shape.AttackRate = r.Byte();
			if ( shape.Release.Length > 0 ) shape.ReleaseRate = r.Byte();
			if ( shape.Decay > 0 ) shape.SustainRate = r.Byte();
		}
		foreach ( var shape in shapes ) shape.Speed = r.Byte();
		foreach ( var shape in shapes ) if ( shape.Speed > 0 ) shape.Depth = r.Byte();
		foreach ( var shape in shapes ) if ( shape.Depth > 0 ) shape.Delay = r.Byte();
	}
}

// JS5 strips Ogg framing and shares the Vorbis setup across the entire bank.
// Restore it in memory so s&box can decode the original packets.
internal sealed class Sample530
{
	public int Rate, Start, End;
	public bool PingPong;
	public short[] Pcm;
	public byte[] Ogg;

	public Sample530( byte[] sound )
	{
		Rate = 22050;
		var pcm = CacheSound.Synthesize(sound,true);
		Pcm = new short[pcm.Length/2];
		for ( int i = 0; i < Pcm.Length; i++ ) Pcm[i] = BitConverter.ToInt16(pcm,2*i);
		var tail = new Buffer530(sound,sound.Length-4);
		Start = tail.Short()*Rate/1000;
		End = tail.Short()*Rate/1000;
	}

	public Sample530( byte[] setup, byte[] data )
	{
		var r = new Buffer530(data);
		Rate = r.Int();
		int count = r.Int();
		Start = r.Int();
		End = r.Int();
		if ( End < 0 ) { End = ~End; PingPong = true; }
		int packets = r.Int();
		int serial = 1, sequence = 0;
		using var stream = new MemoryStream();
		void Page( byte flags,long position,byte[] packet )
		{
			int segments = packet.Length/255+1;
			if ( segments > 255 ) throw new InvalidDataException("Oversized Vorbis packet");
			var page = new byte[27+segments+packet.Length];
			"OggS"u8.CopyTo(page);
			page[5] = flags;
			BitConverter.GetBytes(position).CopyTo(page,6);
			BitConverter.GetBytes(serial).CopyTo(page,14);
			BitConverter.GetBytes(sequence++).CopyTo(page,18);
			page[26] = (byte)segments;
			for ( int i = 0; i < segments; i++ ) page[27+i] = (byte)Math.Min(255,packet.Length-i*255);
			packet.CopyTo(page,27+segments);
			uint crc = 0;
			foreach ( byte value in page )
			{
				crc ^= (uint)value<<24;
				for ( int bit = 0; bit < 8; bit++ ) crc = (crc<<1)^((crc>>31)*0x04c11db7u);
			}
			BitConverter.GetBytes(crc).CopyTo(page,22);
			stream.Write(page);
		}
		byte[] header = new byte[30];
		header[0] = 1;
		"vorbis"u8.CopyTo(header.AsSpan(1));
		header[11] = 1;
		BitConverter.GetBytes(Rate).CopyTo(header,12);
		header[28] = setup[0];
		header[29] = 1;
		Page(2,0,header);
		Page(0,0,[3,.."vorbis"u8,0,0,0,0,0,0,0,0,1]);
		Page(0,0,[5,.."vorbis"u8,..setup.AsSpan(1)]);
		int step = (1<<(setup[0]&15))/2;
		for ( int i = 0; i < packets; i++ )
		{
			int length = 0, b;
			do { b = r.Byte(); length += b; } while ( b == 255 );
			bool last = i+1 == packets;
			Page(last ? (byte)4 : (byte)0,last ? count : Math.Min(count,i*step),r.Take(length));
		}
		Ogg = stream.ToArray();
	}
}
