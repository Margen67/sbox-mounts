using System;

namespace Nu2;

internal sealed class Terrain : BinaryData
{
	internal readonly List<Vector3> Vertices = [];
	internal readonly List<int> Indices = [];

	internal Terrain( byte[] data ) : base( data )
	{
		int table = checked(Int( 0 ) * 2);
		int count = Short( table );
		if ( table < 4 || count > (data.Length - table) / 52 ) throw new InvalidDataException( "Invalid TER table" );
		int pos = 4;
		for ( int i = 0; i < count; i++ )
		{
			int group = table + i * 52;
			int end = checked(pos + Int( group + 4 ) * 2);
			if ( end < pos || end > table ) throw new InvalidDataException( "Invalid TER group" );
			if ( Short( group + 20 ) == 0 )
			{
				var origin = Point( group + 8 );
				while ( pos < end && data[pos] < 128 )
				{
					int faces = Short( pos + 2 );
					pos += 20;
					if ( faces * 100 > end - pos ) throw new InvalidDataException( "Short TER block" );
					for ( int j = 0; j < faces; j++, pos += 100 )
					{
						int v = Vertices.Count;
						for ( int k = 0; k < 3; k++ ) Vertices.Add( World( origin + Point( pos + 24 + k * 12 ) ) );
						Indices.AddRange( [v, v + 2, v + 1] );
						// A sentinel second normal distinguishes triangles from quads.
						float second = BitConverter.ToSingle( data, pos + 88 );
						if ( second == 65536 || !float.IsFinite( second ) ) continue;
						Vertices.Add( World( origin + Point( pos + 60 ) ) );
						Indices.AddRange( [v + 1, v + 2, v + 3] );
					}
				}
			}
			pos = end;
		}
	}
}
