using System;

namespace Nu2;

internal sealed partial class SceneData
{
	// PC vertex colors are BGRA. The material color field uses RGBA.
	internal Color32 VertexTint( int p ) => new( Data[p + 2], Data[p + 1], Data[p], Data[p + 3] );

	bool OpaqueBase( int mat, Batch batch )
	{
		int id = Short( mat + 0x74 );
		return Data[mat + 203] == 255 && batch.Vertices.All( v => v.Color.a >= 127 ) &&
			(Levels( id ) == 0 || (Int( Textures[id].Offset + 84 ) == 0x31545844 &&
				(Int( Textures[id].Offset + 80 ) & 1) == 0));
	}

	internal sealed class Batch
	{
		internal int Overlay;
		internal readonly List<Vertex> Vertices = [];
		internal readonly List<int> Indices = [];
	}

	readonly record struct Part( int Material, Batch Batch, int Start, int Count, int FirstIndex, int EndIndex )
	{
		internal Vertex At( int i ) => Batch.Vertices[Start + i];
	}

	// Layered NU20 surfaces have a full pass, an overlay with matching vertices,
	// and an alternate single-pass mesh which may use different triangle diagonals.
	void MergeLayers( List<Part> parts )
	{
		foreach ( var group in parts.GroupBy( p => BBox.FromPoints( p.Batch.Vertices
			.Skip( p.Start ).Take( p.Count ).Select( v => v.Position ) ) ) )
		{
			foreach ( var p in group )
			{
				int flags = Int( p.Material + 0x26c );
				if ( (flags & 64) != 0 || (Int( p.Material + 64 ) & 15) == 2 ) continue;
				HashSet<Vector3> positions = null;
				foreach ( var other in group )
				{
					if ( other.Material == p.Material ) continue;
					int variant = Int( other.Material + 0x26c );
					if ( variant == (flags | 64) && Short( p.Material + 116 ) == Short( other.Material + 116 ) )
					{
						positions ??= Enumerable.Range( 0, p.Count ).Select( i => p.At( i ).Position ).ToHashSet();
						if ( !positions.SetEquals( Enumerable.Range( 0, other.Count ).Select( i => other.At( i ).Position ) ) ) continue;
					}
					else
					{
						if ( (flags & 0x100000) == 0 || variant != flags || p.Count != other.Count ) continue;
						int mode = Int( other.Material + 64 ) & 15;
						if ( mode is not (1 or 2) || p.Batch.Overlay != 0 && p.Batch.Overlay != other.Material ) continue;
						if ( !Enumerable.Range( 0, p.Count ).All( i => p.At( i ).Position == other.At( i ).Position ) ) continue;
						if ( !Enumerable.Range( 0, p.Count ).Any( i => other.At( i ).Color.a < p.At( i ).Color.a ) ) continue;
						p.Batch.Overlay = other.Material;
						for ( int i = 0; i < p.Count; i++ )
						{
							var vertex = p.At( i );
							var layer = other.At( i );
							vertex.TexCoord1 = new Vector4( layer.TexCoord0.x, layer.TexCoord0.y, layer.Color.a / 127f, 0 );
							p.Batch.Vertices[p.Start + i] = vertex;
						}
					}
					// Preserve offsets until all parts have been visited.
					for ( int i = other.FirstIndex; i < other.EndIndex; i++ ) other.Batch.Indices[i] = -1;
				}
			}
		}
		foreach ( var batch in parts.Select( p => p.Batch ).Distinct() ) batch.Indices.RemoveAll( i => i < 0 );
	}

	static bool SortsAfter( Vector3 a, Vector3 b ) =>
		a.x != b.x ? a.x > b.x : a.y != b.y ? a.y > b.y : a.z > b.z;

	// Secondary texture and lighting passes often redraw the same triangles.
	// Keep the base surface, retaining any unique faces in the later passes.
	static void RemoveOverdraw( Dictionary<int, Batch> batches, Func<int, int> priority )
	{
		var seen = new HashSet<(Vector3, Vector3, Vector3)>();
		foreach ( var (material, batch) in batches.OrderBy( pair => priority( pair.Key ) ) )
		{
			int pass = priority( material );
			if ( pass == 3 ) continue;
			var ix = batch.Indices;
			int write = 0;
			for ( int i = 0; i < ix.Count; i += 3 )
			{
				var a = batch.Vertices[ix[i]].Position;
				var b = batch.Vertices[ix[i + 1]].Position;
				var c = batch.Vertices[ix[i + 2]].Position;
				// Rotate to the smallest corner without changing winding. Authored
				// opposite faces are distinct when backface culling is enabled.
				if ( SortsAfter( a, b ) && !SortsAfter( b, c ) ) (a, b, c) = (b, c, a);
				else if ( SortsAfter( a, c ) ) (a, b, c) = (c, a, b);
				if ( !seen.Add( (a, b, c) ) ) continue;
				ix[write++] = ix[i];
				ix[write++] = ix[i + 1];
				ix[write++] = ix[i + 2];
			}
			ix.RemoveRange( write, ix.Count - write );
		}
	}

	internal Dictionary<int, Batch> Geometry( Terrain terrain = null )
	{
		var batches = new Dictionary<int, Batch>();
		var parts = new List<Part>();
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
				var tint = new Color32( 127, 127, 127, 127 );
				if ( (flags & 256) != 0 && color + 4 <= stride )
					tint = VertexTint( p + color );
				Vector2 tex = default;
				if ( (flags & 0x3800) != 0 && uv + 8 <= stride ) tex = new( Float( p + uv ), Float( p + uv + 4 ) );
				var direction = World( pose.Rotate( n ) ).Normal;
				var tangent = direction.Cross( Math.Abs( direction.z ) < 0.9f ? Vector3.Up : Vector3.Forward ).Normal;
				if ( (flags & 0x20) != 0 && 16 + normal <= stride )
				{
					int t = p + 12 + normal;
					var source = new Vector3( Data[t], Data[t + 1], Data[t + 2] ) / 127.5f - Vector3.One;
					var axis = World( pose.Rotate( source ) ).Normal;
					if ( Math.Abs( axis.Dot( direction ) ) < 0.99f ) tangent = axis;
				}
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
			if ( terrain != null && (Int( material + 0x26c ) & 0x100040) != 0 )
				parts.Add( new( material, batch, offset, count, firstIndex, batch.Indices.Count ) );
			if ( matrix < 0 && terrain != null && !terrain.Colliders.Contains( matrix ) )
				terrain.AddProp( batch, offset, firstIndex );
		}
		MergeLayers( parts );
		if ( terrain != null ) RemoveOverdraw( batches, mat =>
		{
			int flags = Int( mat + 0x26c ), blend = Int( mat + 64 ) & 15;
			if ( (flags & 0x100000) != 0 )
			{
				if ( blend == 2 || (blend == 1 && !OpaqueBase( mat, batches[mat] )) ) return 2;
				return (flags & 64) != 0 ? 1 : 0;
			}
			if ( blend is 2 or 3 || (Int( mat + 64 ) & 0x4000) != 0 ) return 3;
			return (flags & 64) != 0 ? 2 : 0;
		} );
		return batches;
	}
}
