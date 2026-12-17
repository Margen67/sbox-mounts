using System;

namespace Nu2;

// TCS RTL files hold a fixed-size pool of 140-byte light records, followed by auxiliary tables.
internal sealed class LightFile( byte[] data ) : BinaryData( data )
{
	internal enum Type : byte
	{
		Ambient = 1, Point = 2, Flicker = 3, Directional = 4, Camera = 5, Blend = 6, Jitter = 8
	}

	internal record struct Source( Type Kind, Vector3 Position, Vector3 Direction, Vector3 Color, float Range, float Inner );

	internal IEnumerable<Source> Read()
	{
		const int stride = 140;
		int count = Int( 0 ) switch
		{
			3 => 64,
			4 or 5 => 128,
			_ => throw new InvalidDataException( "Unsupported RTL version" )
		};
		if ( Data.Length < 4 + count * stride ) throw new InvalidDataException( "Truncated RTL pool" );

		for ( int i = 0; i < count; i++ )
		{
			int p = 4 + i * stride;
			var kind = (Type)Data[p + 88];
			// Empty slots and subtractive lights cannot contribute additive illumination.
			if ( kind is not (Type.Ambient or Type.Point or Type.Flicker or Type.Directional or Type.Camera or Type.Blend or Type.Jitter) ) continue;
			var color = Point( p + 36 ) * Float( p + 108 );
			if ( color.LengthSquared < 0.000001f ) continue;
			var direction = World( Point( p + 12 ) ).Normal;
			var radii = World( new Vector3( Float( p + 60 ), 0, Float( p + 64 ) ) );
			float range = Math.Max( radii.x, radii.y );
			if ( kind is Type.Camera or Type.Directional )
			{
				if ( direction.LengthSquared < 0.5f ) continue;
			}
			else if ( kind != Type.Ambient && range <= 0 ) continue;
			yield return new( kind, World( Point( p ) ), direction, color, range, Math.Min( radii.x, radii.y ) );
		}
	}
}
