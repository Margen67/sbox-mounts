using System;

namespace Nu2;

internal sealed partial class SceneData
{
	internal static bool NeedsBlending( int blend, int texture, float opacity ) =>
		blend is 2 or 3 || (blend == 1 && (texture != ushort.MaxValue || opacity < 1));

	internal sealed class Batch
	{
		internal readonly List<Vertex> Vertices = [];
		internal readonly List<int> Indices = [];
	}

	internal Dictionary<int, Batch> Geometry( Terrain terrain = null )
	{
		var batches = new Dictionary<int, Batch>();
		long total = 0;
		foreach ( var (mesh, material, matrix) in Draws )
		{
			// Two early PC scenes use 16-bit triangle counts and earlier buffer fields.
			bool early = Short( mesh + 6 ) is >= 12 and <= 255;
			int primitive = Int( mesh ), triangles = early ? Short( mesh + 4 ) : Int( mesh + 4 );
			int stride = Short( mesh + (early ? 6 : 8) );
			int fields = mesh + (early ? 16 : 20);
			int first = Int( fields ), count = Int( fields + 4 ), start = Int( fields + 8 );
			if ( count == 0 || triangles == 0 ) continue;
			if ( primitive is not (5 or 6) || stride < 12 || count < 0 || first < 0 || start < 0 || triangles < 0 )
				throw new InvalidDataException( $"Invalid mesh at {mesh}" );

			var vb = vertices[Int( mesh + 36 )];
			var ib = indices[Int( fields + 12 )];
			int length = checked(primitive == 6 ? triangles + 2 : triangles * 3);
			total += count + (long)length;
			if ( total > 24000000 || (long)first + count > vb.Size / stride || (long)start + length > ib.Size / 2 )
				throw new InvalidDataException( "Mesh exceeds buffer limits" );

			if ( !batches.TryGetValue( material, out var batch ) ) batches[material] = batch = new();
			int offset = batch.Vertices.Count;
			int firstIndex = batch.Indices.Count;
			int flags = Int( material + 0x1f0 );
			int Field( int packed, int full ) => (flags & packed) != 0 ? 4 : (flags & full) != 0 ? 12 : 0;
			int normal = Field( 0x880008, 4 );
			int color = 12 + normal + Field( 0x1000020, 16 ) + Field( unchecked((int)0x82000080), 64 );
			int uv = color + Field( 256, 0 ) + Field( 0x600, 0 );
			var pose = matrix < 0 ? instances[~matrix] : ReadPose( matrix );
			if ( poses.TryGetValue( matrix, out var parent ) ) pose = parent.Combine( pose );

			for ( int i = 0; i < count; i++ )
			{
				int p = vb.Offset + (first + i) * stride;
				Vector3 n = new( 0, 1, 0 );
				if ( normal == 4 && stride >= 16 )
					n = new Vector3( Data[p + 12], Data[p + 13], Data[p + 14] ) / 127.5f - Vector3.One;
				else if ( normal == 12 && stride >= 24 ) n = Point( p + 12 );
				var tint = new Color32( 255, 255, 255, 255 );
				if ( (flags & 256) != 0 && color + 4 <= stride )
					tint = new( Data[p + color], Data[p + color + 1], Data[p + color + 2], Data[p + color + 3] );
				Vector2 tex = default;
				if ( (flags & 0x3800) != 0 && uv + 8 <= stride ) tex = new( Float( p + uv ), Float( p + uv + 4 ) );
				var direction = World( pose.Rotate( n ) ).Normal;
				var tangent = direction.Cross( Math.Abs( direction.z ) < 0.9f ? Vector3.Up : Vector3.Forward ).Normal;
				batch.Vertices.Add( new Vertex
				{
					Position = World( pose.Rotate( Point( p ) ) + pose.Origin ),
					Normal = direction, Tangent = new Vector4( tangent, -1 ), TexCoord0 = tex, Color = tint
				} );
			}

			int Index( int i ) => Short( ib.Offset + (start + i) * 2 );
			bool mirror = pose.X.Cross( pose.Y ).Dot( pose.Z ) > 0;
			for ( int i = 0; i < triangles; i++ )
			{
				int j = primitive == 6 ? i : i * 3;
				int a = Index( j ), b = Index( j + 1 ), c = Index( j + 2 );
				if ( a == b || b == c || a == c || Math.Max( a, Math.Max( b, c ) ) >= count ) continue;
				if ( mirror != (primitive == 6 && (i & 1) != 0) ) (a, b) = (b, a);
				batch.Indices.Add( offset + a );
				batch.Indices.Add( offset + b );
				batch.Indices.Add( offset + c );
			}
			if ( matrix < 0 && terrain != null && !terrain.Colliders.Contains( matrix ) )
				terrain.AddProp( batch, offset, firstIndex );
		}
		return batches;
	}
}
