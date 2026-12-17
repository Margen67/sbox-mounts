using System;

namespace Nu2;

internal sealed partial class SceneData
{
	readonly Dictionary<int, Pose> poses = [];
	readonly HashSet<int> hidden = [];

	internal readonly record struct Pose( Vector3 X, Vector3 Y, Vector3 Z, Vector3 Origin )
	{
		internal static Pose FromAngles( Vector3 origin, int x, int y, int z )
		{
			const float step = MathF.Tau / 65536;
			float sx = MathF.Sin( x * step ), cx = MathF.Cos( x * step );
			float sy = MathF.Sin( y * step ), cy = MathF.Cos( y * step );
			float sz = MathF.Sin( z * step ), cz = MathF.Cos( z * step );
			var yaw = new Pose( new( cy, 0, -sy ), new( 0, 1, 0 ), new( sy, 0, cy ), origin );
			var pitch = new Pose( new( 1, 0, 0 ), new( 0, cx, sx ), new( 0, -sx, cx ), default );
			var roll = new Pose( new( cz, sz, 0 ), new( -sz, cz, 0 ), new( 0, 0, 1 ), default );
			return yaw.Combine( pitch ).Combine( roll );
		}

		internal Vector3 Rotate( Vector3 v ) => X * v.x + Y * v.y + Z * v.z;
		internal Pose Combine( Pose child ) => new( Rotate( child.X ), Rotate( child.Y ), Rotate( child.Z ),
			Origin + Rotate( child.Origin ) );
	}

	Pose ReadPose( int p ) => p == 0
		? new( new( 1, 0, 0 ), new( 0, 1, 0 ), new( 0, 0, 1 ), Vector3.Zero )
		: new( Point( p ), Point( p + 16 ), Point( p + 32 ), Point( p + 48 ) );

	void ReadRig( int header, int objects, int objectCount )
	{
		int bones = Int( header + 0x164 );
		int parts = Int( header + 0x18c );
		if ( bones == 0 || parts == 0 ) return;
		if ( bones is < 0 or > 512 || parts is < 0 or > 512 ) throw new InvalidDataException( "Invalid rig size" );

		int records = Pointer( header + 0x168 );
		int bind = Pointer( header + 0x16c );
		int table = Pointer( header + 0x190 );
		if ( records == 0 || bind == 0 || table == 0 ) return;
		var transforms = new Pose[bones];
		for ( int i = 0; i < bones; i++ )
		{
			int parent = Data[records + 96 * i + 80];
			var local = ReadPose( bind + 64 * i );
			transforms[i] = parent < i ? transforms[parent].Combine( local ) : local;
		}

		// A part contains one link per bone. The third pointer in each link
		// references a DISP special object. Multiple parts can describe LODs.
		for ( int i = 0; i < parts; i++ )
		{
			int part = table + 20 * i;
			int name = Pointer( part ), links = Pointer( part + 4 );
			if ( name == 0 || links == 0 ) continue;
			bool low = Name( name ).Contains( "LoRes", StringComparison.OrdinalIgnoreCase );
			for ( int j = 0; j < bones; j++ )
			{
				int link = Pointer( links + 4 * j );
				if ( link == 0 ) continue;
				int obj = Pointer( link + 8 );
				if ( obj < objects || obj >= objects + 208 * objectCount || (obj - objects) % 208 != 0 ) continue;
				if ( low ) hidden.Add( obj );
				else poses.TryAdd( obj, transforms[j] );
			}
		}
		if ( poses.Count == 0 ) hidden.Clear();
		else hidden.ExceptWith( poses.Keys );
	}
}
