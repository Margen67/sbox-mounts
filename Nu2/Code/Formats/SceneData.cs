using System;

namespace Nu2;

// PC v2 payload precedes NU20. Pointers within NU20 are self-relative.
// See tt-oldera-tools/nu20.py and BrickBench's display and spline readers.
internal sealed partial class SceneData : BinaryData
{
	internal readonly List<(int Offset, int Size)> Textures = [];
	internal readonly Dictionary<string, Vector3[]> Splines = new( StringComparer.OrdinalIgnoreCase );
	internal readonly List<(int Mesh, int Material, int Matrix)> Draws = [];
	readonly HashSet<int> meshes = [];
	readonly List<int> materials = [];
	readonly List<(int Offset, int Size)> vertices = [], indices = [];
	internal int MeshCount => meshes.Count;

	public SceneData( byte[] data ) : base( data )
	{
		int root = checked(4 + Int( 0 ));
		if ( root < 6 || Int( root ) != 0x3032554e ) throw new InvalidDataException( "Expected NU20" );
		int end = checked(root - Int( root + 4 ));
		if ( end > data.Length || end <= root ) throw new InvalidDataException( "Invalid NU20 length" );
		for ( int p = root + 16; p <= end - 8; )
		{
			int length = Int( p + 4 );
			// GHG appends untagged records after VBIB.
			if ( Int( p ) == 0x42494256 ) break;
			if ( length < 8 || length > end - p ) throw new InvalidDataException( "Invalid chunk" );
			if ( Int( p ) == 0x30545353 ) ReadSplines( root, p + 8, p + length );
			p += length;
		}

		int header = checked(root + 32 + Int( root + 28 ));
		int textures = Count( header, 4 );
		int pos = 6;
		while ( Textures.Count < textures && pos + 28 < root && Int( pos + 24 ) == 0x20534444 )
		{
			int size = Int( pos + 20 );
			pos += 24;
			if ( size < 128 || size > root - pos ) throw new InvalidDataException( "Invalid DDS size" );
			Textures.Add( (pos, size) );
			if ( (Int( pos + 112 ) & 0xfe00) != 0 )
				for ( int i = 0; i < 5; i++ ) Textures.Add( default );
			pos += size;
		}

		void ReadBuffers( List<(int, int)> buffers )
		{
			int count = Short( pos );
			pos += 2;
			for ( int i = 0; i < count; i++ )
			{
				int size = Int( pos );
				pos += 4;
				if ( size < 0 || size > root - pos ) throw new InvalidDataException( "Invalid buffer" );
				buffers.Add( (pos, size) );
				pos += size;
			}
		}

		ReadBuffers( vertices );
		ReadBuffers( indices );
		int table = Pointer( header + 8 );
		int materialCount = Count( header + 12, 4 );
		for ( int i = 0; i < materialCount; i++ ) materials.Add( Pointer( table + i * 4 ) );
		int block = Pointer( header + 0x1cc ) + 16;
		int meshCount = Count( block + 4, 4 );
		for ( int i = 0; i < meshCount; i++ ) meshes.Add( Pointer( Pointer( block ) + i * 4 ) );
		int display = Pointer( header + 0x10c );
		if ( display != 0 ) ReadDisplay( display, header );
	}

	void ReadSplines( int root, int p, int end )
	{
		int count = Count( p, 8 );
		p += 8;
		for ( int i = 0; i < count; i++ )
		{
			int points = Short( p );
			int name = root + 44 + ((Pointer( p + 4 ) - root) & 65535);
			p += 8;
			if ( points * 12 > end - p ) throw new InvalidDataException( "Short spline" );
			var coords = new Vector3[points];
			for ( int j = 0; j < points; j++, p += 12 ) coords[j] = World( Point( p ) );
			if ( name < Data.Length ) Splines[Name( name )] = coords;
		}
	}

	void ReadDisplay( int display, int header )
	{
		int commands = display + 0x98;
		int count = Count( display + 4, 16 );
		int material = 0, matrix = 0;
		for ( int i = 0; i < count; i++ )
		{
			int p = commands + i * 16;
			int target = Pointer( p + 4 );
			switch ( Data[p] )
			{
				case 0x80: material = target; break;
				case 0x83: matrix = target; break;
				case 0x84: material = matrix = 0; break;
				case 0x82 when material != 0 && meshes.Contains( target ):
					Draws.Add( (target, material, matrix) );
					break;
			}
		}

		// Special objects reference a model made of parallel command/material arrays.
		int models = Pointer( display + 20 );
		int modelCount = Count( display + 16, 12 );
		int objects = Pointer( display + 0x70 );
		int objectCount = Count( display + 0x6c, 208 );
		ReadRig( header, objects, objectCount );
		for ( int i = 0; i < objectCount; i++ )
		{
			int obj = objects + i * 208;
			if ( hidden.Contains( obj ) ) continue;
			int model = Pointer( obj + 176 );
			if ( model < models || model >= models + modelCount * 12 ) continue;
			int parts = Count( model, 4 );
			int mats = Pointer( model + 4 ), ids = Pointer( model + 8 );
			if ( parts > count || Draws.Count + parts > 1000000 ) throw new InvalidDataException( "Invalid model parts" );
			for ( int j = 0; j < parts; j++ )
			{
				int id = Int( ids + j * 4 ), mat = Int( mats + j * 4 );
				if ( (uint)id >= count || (uint)mat >= materials.Count ) continue;
				int mesh = Pointer( commands + 16 * id + 4 );
				if ( meshes.Contains( mesh ) ) Draws.Add( (mesh, materials[mat], obj) );
			}
		}
	}
}
