using System.Text.Json;

namespace RuneScape;

// Coordinates are world tiles until the final conversion to s&box axes.
internal sealed class RegionData
{
	public struct Tile
	{
		public int Height, Underlay, Overlay, Shape, Rotation, Flags;
	}
	public readonly Tile[,,] Tiles = new Tile[4,64,64];
	public Tile[,] Bed;
	public readonly List<(int Id,int Plane,int X,int Y,int Shape,int Angle)> Locations = new();
	public readonly List<(int Plane,int X,int Y,int Z,int Radius,int Color,int Preset)> Lights = new();
	// RT4 Environment defaults apply even to maps without an environment block.
	public int Sun = 16777215, Fog = 13156520, Depth;
	public float Ambient = 1.1523438f, Diffuse = 0.69921875f, Opposite = 1.2f;
	public Vector3 Direction = new( 50,-50,60 );

	public static Dictionary<int,int[]> Keys( Cache530 cache )
	{
		using var input = cache.Configs( "xteas" );
		using var doc = JsonDocument.Parse( input );
		var result = new Dictionary<int,int[]>();
		foreach ( var row in doc.RootElement.GetProperty( "xteas" ).EnumerateArray() )
			result[int.Parse( row.GetProperty( "regionId" ).ToString() )] =
				row.GetProperty( "keys" ).ToString().Split( ',' ).Select( int.Parse ).ToArray();
		return result;
	}

	public static RegionData Read( Cache530 cache, int x, int y, Dictionary<int,int[]> keys )
	{
		int terrain = cache.Region( $"m{x}_{y}" );
		if ( terrain < 0 ) return null;
		var region = new RegionData();
		region.Decode( new( cache.Group( 5, terrain ) ), x, y, false );
		int bed = cache.Region( $"um{x}_{y}" );
		if ( bed >= 0 ) region.Decode( new( cache.Group( 5, bed ) ), x, y, true );
		int scenery = cache.Region( $"l{x}_{y}" );
		if ( scenery >= 0 )
		{
			var r = new Buffer530( cache.Group( 5, scenery, keys.GetValueOrDefault( x * 256 + y ) ) );
			int id = -1;
			while ( true )
			{
				int delta = r.UnsignedSmart();
				if ( delta == 0 ) break;
				while ( delta == 32767 ) { id += delta; delta = r.UnsignedSmart(); }
				id += delta;
				int position = 0;
				for ( int step = r.UnsignedSmart(); step != 0; step = r.UnsignedSmart() )
				{
					position += step - 1;
					int detail = r.Byte();
					region.Locations.Add( (id,position >> 12,position >> 6 & 63,position & 63,detail >> 2,detail & 3) );
				}
			}
		}
		return region;
	}

	void Decode( Buffer530 r, int rx, int ry, bool underwater )
	{
		if ( underwater ) Bed = new Tile[64,64];
		for ( int p = 0; p < (underwater ? 1 : 4); p++ )
		for ( int x = 0; x < 64; x++ )
		for ( int y = 0; y < 64; y++ )
		{
			Tile tile = default;
			while ( true )
			{
				int op = r.Byte();
				if ( op < 2 )
				{
					int h = op == 1 ? r.Byte() : 0;
					if ( underwater ) tile.Height = Tiles[0,x,y].Height - h * 8;
					else
					{
						int offset = op == 0 ? (p == 0 ? Relief( rx*64+x, ry*64+y ) : 240) : h == 1 ? 0 : h * 8;
						tile.Height = (p == 0 ? 0 : Tiles[p-1,x,y].Height) + offset;
					}
					break;
				}
				if ( op <= 49 ) { tile.Overlay = r.Byte(); tile.Shape = (op-2)/4; tile.Rotation = (op-2)&3; }
				else if ( op > 81 ) tile.Underlay = op - 81;
				else tile.Flags = op - 49;
			}
			if ( underwater ) Bed[x,y] = tile;
			else Tiles[p,x,y] = tile;
		}
		if ( underwater ) return;
		while ( r.Remaining > 0 )
		{
			int type = r.Byte();
			if ( type == 129 )
			{
				for ( int i = 0; i < 4; i++ ) if ( r.Byte() == 1 ) r.Skip( 256 );
			}
			else if ( type == 0 )
			{
				int mask = r.Byte();
				if ( (mask&1) != 0 ) Sun = r.Int();
				if ( (mask&2) != 0 ) Ambient = r.Short()/256f;
				if ( (mask&4) != 0 ) Diffuse = r.Short()/256f;
				if ( (mask&8) != 0 ) Opposite = r.Short()/256f;
				if ( (mask&16) != 0 )
				{
					int a = (short)r.Short(), b = (short)r.Short(), c = (short)r.Short();
					Direction = new( -c,a,-b );
				}
				if ( (mask&32) != 0 ) Fog = r.Int();
				if ( (mask&64) != 0 ) Depth = r.Short();
			}
			else if ( type == 1 )
			{
				for ( int n = r.Byte(); n > 0; n-- )
				{
					int p = r.Byte() & 7, x = r.Short(), y = r.Short(), z = r.Short(), range = r.Byte();
					r.Skip( 2*(2*range+1) );
					int color = r.Short(), preset = r.Byte();
					if ( (preset&31) == 31 ) r.Short();
					Lights.Add( (p,x,y,z,range,color,preset) );
				}
			}
			else throw new InvalidDataException( $"Unknown environment {type}" );
		}
	}

	// PerlinNoise.getTileHeight, including the client's integer interpolation.
	static int Relief( int x, int y )
	{
		static int Noise( int x, int y )
		{
			int n = unchecked( x + y * 57 );
			n ^= n << 13;
			return unchecked( ((n*n*15731+789221)*n+1376312589) >> 19 ) & 255;
		}
		static int Smooth( int x, int y ) =>
			(Noise(x-1,y-1)+Noise(x+1,y-1)+Noise(x-1,y+1)+Noise(x+1,y+1))/16 +
			(Noise(x-1,y)+Noise(x+1,y)+Noise(x,y-1)+Noise(x,y+1))/8 + Noise(x,y)/4;
		static int Interpolate( int a, int b, int t, int scale )
		{
			int weight = (65536 - (int)(65536 * Math.Cos( Math.PI*t/scale ))) >> 1;
			return (a*(65536-weight) >> 16) + (b*weight >> 16);
		}
		static int Sample( int x, int y, int step )
		{
			int a = x/step, b = y/step;
			return Interpolate( Interpolate( Smooth(a,b), Smooth(a+1,b), x%step, step ),
				Interpolate( Smooth(a,b+1), Smooth(a+1,b+1), x%step, step ), y%step, step );
		}
		x += 932731;
		y += 556238;
		int value = Sample(x+45365,y+91923,4)-128 + ((Sample(x+10294,y+37821,2)-128)>>1) + ((Sample(x,y,1)-128)>>2);
		return Math.Clamp( (int)(value*0.3)+35, 10, 60 ) * 8;
	}
}
