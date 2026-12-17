using System;

namespace Nu2;

internal sealed class Terrain : BinaryData
{
	internal readonly List<Vector3> Vertices = [];
	internal readonly List<int> Indices = [];
	internal readonly HashSet<int> Colliders = [];
	const int VertexLimit = 8000000;

	internal Terrain( byte[] data, SceneData scene ) : base( data )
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
			switch ( Short( group + 20 ) )
			{
				case 0:
					AddFaces( pos, end, SceneData.FromOrigin( Point( group + 8 ) ) );
					break;
				case 1:
					foreach ( var (id, pose) in scene.Platform( Short( group + 22 ), Point( group + 8 ) ) )
					{
						int first = Indices.Count;
						AddFaces( pos, end, pose );
						if ( Indices.Count > first ) Colliders.Add( id );
					}
					break;
				case 2:
					AddWall( pos, end );
					break;
			}
			pos = end;
		}
	}

	void AddFaces( int pos, int end, SceneData.Pose pose )
	{
		while ( pos < end && Data[pos] < 128 )
		{
			int faces = Short( pos + 2 );
			pos += 20;
			if ( faces * 100 > end - pos || Vertices.Count + faces * 4 > VertexLimit )
				throw new InvalidDataException( "Invalid TER face count" );
			for ( int j = 0; j < faces; j++, pos += 100 )
			{
				int v = Vertices.Count;
				float second = BitConverter.ToSingle( Data, pos + 88 );
				int corners = second == 65536 || !float.IsFinite( second ) ? 3 : 4;
				for ( int k = 0; k < corners; k++ )
					Vertices.Add( World( pose.Origin + pose.Rotate( Point( pos + 24 + k * 12 ) ) ) );
				AddFace( v, v + 1, v + 2 );
				if ( corners == 4 ) AddFace( v + 1, v + 3, v + 2 );
			}
		}
	}

	void AddFace( int a, int b, int c )
	{
		Indices.AddRange( [a, b, c] );
		// TER walls can be approached from either side in free exploration.
		var normal = (Vertices[b] - Vertices[a]).Cross( Vertices[c] - Vertices[a] ).Normal;
		if ( Math.Abs( normal.z ) < 0.3f ) Indices.AddRange( [a, c, b] );
	}

	void AddWall( int pos, int end )
	{
		if ( end - pos < 8 || Int( pos ) != 0x12345678 ) return;
		int count = Short( pos + 4 );
		if ( count * 12 > end - pos - 8 || Vertices.Count + count * 2 > VertexLimit )
			throw new InvalidDataException( "Invalid TER wall" );
		// The original wall is infinite in the vertical direction. Span the playable world.
		for ( int i = 0; i < count; i++ )
		{
			var point = World( Point( pos + 8 + 12 * i ) );
			int v = Vertices.Count;
			Vertices.Add( point.WithZ( -16384 ) );
			Vertices.Add( point.WithZ( 16384 ) );
			if ( i == 0 || Vertices[v - 2] == Vertices[v] ) continue;
			AddFace( v - 2, v - 1, v );
			AddFace( v, v - 1, v + 1 );
		}
	}

	// A placed prop without a collision group still has a mesh in the scene.
	internal void AddProp( SceneData.Batch batch, int firstVertex, int firstIndex )
	{
		int count = batch.Vertices.Count - firstVertex;
		if ( Vertices.Count + count > VertexLimit ) throw new InvalidDataException( "Too many collision vertices" );
		int offset = Vertices.Count - firstVertex;
		for ( int i = firstVertex; i < batch.Vertices.Count; i++ ) Vertices.Add( batch.Vertices[i].Position );
		for ( int i = firstIndex; i < batch.Indices.Count; i++ ) Indices.Add( offset + batch.Indices[i] );
	}
}
