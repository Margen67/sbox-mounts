namespace RuneScape;

internal sealed class Floors
{
	internal sealed class Layer
	{
		public int MapColor = -1, Rgb, Texture = -1, Scale = 128, WaterColor = 1190717, Opacity = 16;
		public bool Blend;
		public int Priority = 8;
		public Layer( Buffer530 r, bool overlay )
		{
			int Rgb24() => r.Byte() << 16 | r.Short();
			for ( int op = r.Byte(); op != 0; op = r.Byte() )
			{
				if ( op == 1 ) Rgb = Rgb24();
				else if ( !overlay )
				{
					if ( op == 2 ) Texture = r.Short();
					else if ( op == 3 ) Scale = r.Short();
					else if ( op != 4 ) throw new InvalidDataException( $"Underlay {op}" );
				}
				else switch ( op )
				{
					case 2: Texture = r.Byte(); break;
					case 3: Texture = r.Short(); break;
					case 5: case 8: case 10: break;
					case 7: MapColor = Rgb24(); break;
					case 9: Scale = r.Short(); break;
					case 11: Priority = r.Byte(); break;
					case 12: Blend = true; break;
					case 13: WaterColor = Rgb24(); break;
					case 14: Opacity = r.Byte(); break;
					default: throw new InvalidDataException( $"Overlay {op}" );
				}
			}
			if ( Texture == 65535 ) Texture = -1;
		}
	}
	public readonly Dictionary<int,Layer> Under = new(), Over = new();
	public readonly Dictionary<int,int> Effects = new(), EffectArgs = new(), Sizes = new(), Average = new();
	readonly Dictionary<int,float> brightness = new(), boost = new();
	public Vector3 Modulate( int texture,Vector3 rgb )
	{
		if ( texture < 0 ) return rgb;
		float white = brightness.GetValueOrDefault(texture), gain = 1+boost.GetValueOrDefault(texture);
		float Adjust( float c ) => MathF.Pow( Math.Min(1,(MathF.Pow(c,1/2.2f)*(1-white)+white)*gain),2.2f );
		return new Vector3(Adjust(rgb.x),Adjust(rgb.y),Adjust(rgb.z));
	}

	public readonly HashSet<int> Opaque = new(), Flipped = new();
	public Floors( Cache530 cache )
	{
		foreach ( int id in cache.Table( 2 )[1] ) Under[id+1] = new( cache.File( 2,1,id ), false );
		foreach ( int id in cache.Table( 2 )[4] ) Over[id+1] = new( cache.File( 2,4,id ), true );
		var r = cache.File( 26,0,0 );
		var valid = r.Take( r.Short() );
		for ( int field = 0; field < 9; field++ )
		for ( int id = 0; id < valid.Length; id++ )
		{
			if ( valid[id] != 1 ) continue;
			int value = field == 8 ? r.Short() : r.Byte();
			if ( field == 1 && value == 1 ) Opaque.Add( id );
			if ( field == 2 ) Sizes[id] = value == 1 ? 64 : 128;
			if ( field == 3 && value == 1 ) Flipped.Add( id );
			if ( field == 4 ) boost[id] = value/256f;
			if ( field == 5 ) brightness[id] = value/256f;
			if ( field == 6 ) Effects[id] = value;
			if ( field == 7 ) EffectArgs[id] = value;
			if ( field == 8 ) Average[id] = value;
		}
	}
}
