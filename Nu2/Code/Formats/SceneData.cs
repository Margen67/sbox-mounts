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

	readonly List<Pose> instances = [];
	readonly Dictionary<int, int> objectByBounds = [];
	readonly Dictionary<int, List<int>> placements = [];
	readonly Dictionary<int, string> names = [];
	int links, linkCount;
	internal int InstanceCount => instances.Count;

	public SceneData( byte[] data, Dictionary<string, List<Pose>> props = null ) : base( data )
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
			if ( Int( p ) == 0x44494e49 && length >= 16 ) // INID maps TER platform IDs to bounds IDs
			{
				linkCount = Count( p + 8, 2 );
				if ( linkCount > (length - 16) / 2 ) throw new InvalidDataException( "Invalid INID table" );
				links = p + 16;
			}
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
		if ( display != 0 ) ReadDisplay( display, header, props );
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

	void ReadDisplay( int display, int header, Dictionary<string, List<Pose>> props )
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
			// Each nonzero LOD cutoff advances to a more detailed model.
			int lod = Pointer( obj + 188 );
			while ( lod != 0 && model + 12 < models + modelCount * 12 && Int( lod ) != 0 )
			{
				model += 12;
				lod += 4;
			}

			int label = Pointer( obj + 180 );
			string name = label == 0 ? "" : Name( label );
			names[obj] = name;
			objectByBounds[Int( obj + 192 )] = obj;
			if ( props != null && props.TryGetValue( name, out var transforms ) )
			{
				if ( instances.Count + transforms.Count > 100000 ) throw new InvalidDataException( "Too many placements" );
				var idsForObject = placements[obj] = [];
				foreach ( var pose in transforms )
				{
					// Negative IDs distinguish GIZ transforms from offsets into the GSC.
					idsForObject.Add( ~instances.Count );
					instances.Add( pose );
				}
			}

			int parts = Count( model, 4 );
			int mats = Pointer( model + 4 ), ids = Pointer( model + 8 );
			if ( parts > count || Draws.Count + (long)parts * (placements.GetValueOrDefault( obj )?.Count ?? 1) > 1000000 ) throw new InvalidDataException( "Invalid model parts" );
			for ( int j = 0; j < parts; j++ )
			{
				int id = Int( ids + j * 4 ), mat = Int( mats + j * 4 );
				if ( (uint)id >= count || (uint)mat >= materials.Count ) continue;
				int mesh = Pointer( commands + 16 * id + 4 );
				if ( !meshes.Contains( mesh ) ) continue;
				if ( placements.TryGetValue( obj, out var copies ) )
				{
					foreach ( int copy in copies ) Draws.Add( (mesh, materials[mat], copy) );
				}
				else Draws.Add( (mesh, materials[mat], obj) );
			}
		}
	}

	internal IEnumerable<(int Id, Pose Transform)> Platform( int index, Vector3 origin )
	{
		if ( index >= linkCount || !objectByBounds.TryGetValue( Short( links + 2 * index ), out int obj ) )
		{
			yield return (0, FromOrigin( origin ));
			yield break;
		}

		// Keep scripted sliding doors passable in exploration mode.
		if ( names[obj].Contains( "door", StringComparison.OrdinalIgnoreCase ) ) yield break;
		if ( placements.TryGetValue( obj, out var copies ) )
		{
			foreach ( int copy in copies ) yield return (copy, instances[~copy]);
		}
		else yield return (obj, ReadPose( obj + 64 ));
	}

	internal static Pose FromOrigin( Vector3 origin ) => new( new( 1, 0, 0 ), new( 0, 1, 0 ), new( 0, 0, 1 ), origin );
}
