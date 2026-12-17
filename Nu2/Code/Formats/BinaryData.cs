using System;
using System.Text;

namespace Nu2;

internal class BinaryData( byte[] data )
{
	protected readonly byte[] Data = data;
	protected int Int( int p ) => BitConverter.ToInt32( Data, p );
	protected int Short( int p ) => BitConverter.ToUInt16( Data, p );
	protected int Pointer( int p ) => Int( p ) == 0 ? 0 : checked(p + Int( p ));
	protected float Float( int p )
	{
		var value = BitConverter.ToSingle( Data, p );
		if ( !float.IsFinite( value ) ) throw new InvalidDataException( "Non-finite component" );
		return value;
	}

	protected int Count( int p, int stride )
	{
		int count = Int( p );
		if ( count < 0 || count > Math.Min( Data.Length / stride, 1000000 ) )
			throw new InvalidDataException( $"Invalid count at {p}" );
		return count;
	}

	// Swapping Y and Z changes handedness, so render and TER winding must reverse. The hub's narrow doors measure ~0.55 units across.
	// At 160 inches/unit they have room for a standard player hull.
	internal static Vector3 World( Vector3 v ) => new Vector3( v.x, v.z, v.y ) * 160;
	protected Vector3 Point( int p ) => new( Float( p ), Float( p + 4 ), Float( p + 8 ) );
	protected string Name( int p )
	{
		int end = Array.IndexOf( Data, (byte)0, p, Math.Min( 512, Data.Length - p ) );
		return end < 0 ? "" : Encoding.Latin1.GetString( Data, p, end - p );
	}
}
