global using Sandbox;
global using Sandbox.Mounting;
global using System;
global using System.IO;
global using System.Threading.Tasks;

namespace RuneScape;

internal sealed class CacheModel( int id, NpcDefinition npc = null, CatalogEntry entry = null ) : ResourceLoader<RuneScapeMount>
{
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.TexCoord] public Vector2 UV;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	static byte Channel( int hsl, double offset )
	{
		double h = ((hsl >> 10) + 0.5) / 64 + offset;
		h -= Math.Floor( h );
		double s = ((hsl >> 7 & 7) + 0.5) / 8;
		double l = (hsl & 127) / 128.0;
		double amplitude = s * Math.Min( l, 1 - l );
		double weight = Math.Clamp( Math.Min( 6 * h, 4 - 6 * h ), 0, 1 );
		return (byte)Math.Round( (l + amplitude * (2 * weight - 1)) * 255 );
	}

	protected override object Load()
	{
		var rig = new CacheRig( Host.Reader(), npc, entry );
		rig.Read( id );
		if ( rig.Faces.Count == 0 ) return null;
		var model = Model.Builder.WithName( Path );
		var bounds = BBox.FromPoints( rig.Positions );
		if ( npc == null || npc.ObjectNpc )
		{
			model.AddMesh( MakeMesh( rig, bounds ) );
			var half = bounds.Size * 0.5f;
			model.AddCollisionBox( new Vector3( Math.Max( half.x, 0.5f ), Math.Max( half.y, 0.5f ), Math.Max( half.z, 0.5f ) ),
				bounds.Center, Rotation.Identity );
			return model.Create();
		}

		model.WithSurface( "flesh" );
		int count = rig.Parts.Count;
		var flesh = GameResource.Load<Surface>( "surfaces/flesh.surface" );
		var hitboxes = model.AddHitboxSet();
		var bones = new ModelBuilder.Bone[count];

		var boneBounds = new BBox[count];
		var bind = new Transform[count];
		for ( int i = 0; i < count; i++ )
			bind[i] = new Transform( rig.Center( rig.Parts[i].Pivot ) );
		// SceneModel culls animated models by the individual bone-local boxes.
		for ( int v = 0; v < rig.Positions.Count; v++ )
		{
			int bone = rig.Skin[v];
			boneBounds[bone] = boneBounds[bone].AddPoint( rig.Positions[v] - bind[bone].Position );
		}
		for ( int i = 0; i < count; i++ )
		{
			var part = rig.Parts[i];
			int p = part.Parent;
			var center = rig.Center( part.Label ) - bind[i].Position;
			var half = part.Half * RuneNpc.Size;
			if ( rig.Bodies == 1 && i == 0 )
			{
				center = bounds.Center - bind[i].Position;
				half = new Vector3( Math.Max( bounds.Size.x / 2, 1 ), Math.Max( bounds.Size.y / 2, 1 ), Math.Max( bounds.Size.z / 2, 1 ) );
			}
			string name = $"part{i}";
			bones[i] = new ModelBuilder.Bone( name, p < 0 ? null : bones[p].Name, bind[i].Position, Rotation.Identity ) { Bounds = boneBounds[i] };
			if ( i >= rig.Bodies ) continue;
			hitboxes.AddBox( $"hit_{name}", name, new BBox( center - half, center + half ) ).WithSurface( "flesh" );
			var body = model.AddBody( i < 2 ? 5f : 1.5f, flesh, name ).SetBindPose( bind[i] ).SetDamping( 0.1f, 0.6f );
			body.AddBox( half, new Transform( center ) );
			if ( p >= 0 )
				model.AddBallJoint( i, p, Transform.Zero, bind[p].ToLocal( bind[i] ), false )
					.WithSwingLimit( 65 ).WithTwistLimit( -45, 45 );
		}
		model.AddBones( bones );
		model.WithMass( 26.5f );

		// Include animated poses in culling bounds. The source mesh can be a
		// small part positioned well away from its bind-space origin.
		var animationBounds = bounds;
		bool hasIdle = false;
		foreach ( var (name, sequence) in rig.Clips )
		{
			if ( sequence is < 0 or >= 65535 ) continue;
			try
			{
				var (ticks, poses) = rig.Sequence( sequence, name == "death" );
				if ( poses.Length == 0 || ticks.Sum() <= 0 ) continue;
				// AnimationBuilder uses a single frame rate. Keep the original clip
				// duration and let the engine interpolate the cache's key poses.
				float rate = 50f * poses.Length / ticks.Sum();
				if ( name == "idle" ) hasIdle = true;
				var world = new Transform[count];
				foreach ( var pose in poses )
				{
					for ( int i = 0; i < count; i++ )
					{
						int p = rig.Parts[i].Parent;
						world[i] = p < 0 ? pose[i] : world[p].ToWorld( pose[i] );
						animationBounds = animationBounds.AddPoint( world[i].Position );
					}
				}
				var animation = model.AddAnimation( name, rate ).WithLooping( name is "idle" or "walk" )
					.WithInterpolationDisabled( false );
				foreach ( var pose in poses ) animation.AddFrame( pose );
			}
			catch ( InvalidDataException e )
			{
				Log.Warning( $"NPC {npc.Id}, sequence {sequence}: {e.Message}" );
			}
		}
		if ( !hasIdle )
		{
			var rest = new Transform[count];
			for ( int i = 0; i < count; i++ )
			{
				int parent = rig.Parts[i].Parent;
				rest[i] = parent < 0 ? bind[i] : bind[parent].ToLocal( bind[i] );
			}
			model.AddAnimation( "idle", 1 ).WithLooping( true ).AddFrame( rest );
		}
		model.AddMesh( MakeMesh( rig, animationBounds ) );
		return model.Create();
	}

	Mesh MakeMesh( CacheRig rig, BBox bounds )
	{
		int faces = rig.Faces.Count;
		var positions = rig.Positions;
		var skin = rig.Skin;

		// Sample the center of each face's palette entry.
		int width = 64;
		while ( width * width < faces ) width *= 2;
		var pixels = new byte[width * width * 4];
		var vertices = new Vertex[faces * 3];
		var indices = new int[vertices.Length];
		// Keep cache flat faces and sharp creases. Smooth only connected
		// triangles sharing a source vertex, including across palette seams.
		var normals = new Vector3[faces];
		var adjacent = new List<int>[positions.Count];
		for ( int i = 0; i < faces; i++ )
		{
			var (a, b, c, _) = rig.Faces[i];
			normals[i] = Vector3.Cross( positions[b] - positions[a], positions[c] - positions[a] ).Normal;
			if ( rig.Flat[i] ) continue;
			(adjacent[a] ??= new()).Add( i );
			(adjacent[b] ??= new()).Add( i );
			(adjacent[c] ??= new()).Add( i );
		}
		for ( int i = 0; i < faces; i++ )
		{
			var (a, b, c, color) = rig.Faces[i];
			pixels[i * 4] = Channel( color, 1.0 / 3 );
			pixels[i * 4 + 1] = Channel( color, 0 );
			pixels[i * 4 + 2] = Channel( color, -1.0 / 3 );
			pixels[i * 4 + 3] = 255;
			for ( int j = 0; j < 3; j++ )
			{
				int k = j == 0 ? a : j == 1 ? b : c;
				var normal = normals[i];
				if ( !rig.Flat[i] )
				{
					var sum = Vector3.Zero;
					foreach ( int other in adjacent[k] )
						if ( Vector3.Dot( normal, normals[other] ) >= 0.5f ) sum += normals[other];
					if ( !sum.IsNearlyZero() ) normal = sum.Normal;
				}
				indices[i * 3 + j] = i * 3 + j;
				vertices[i * 3 + j] = new Vertex
				{
					Position = positions[k], Normal = normal,
					UV = new Vector2( i % width + 0.5f, i / width + 0.5f ) / width,
					Bones = new Color32( skin[k], 0, 0, 0 ), Weights = new Color32( 255, 0, 0, 0 )
				};
			}
		}
		var material = Material.Create( $"{Path}_skin.vmat", "standard" );
		material.SetFeature( "F_RENDER_BACKFACES", 0 );
		material.Set( "g_tColor", Texture.Create( width, width ).WithData( pixels ).Finish() );
		material.Set( "g_tNormal", Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 255 } ).Finish() );
		material.Set( "g_tRoughness", Texture.White );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		var mesh = new Mesh( material ) { Bounds = bounds };
		mesh.CreateVertexBuffer( vertices.Length, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		return mesh;
	}
}
