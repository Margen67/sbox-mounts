global using Sandbox;
global using Sandbox.Mounting;
global using System;
global using System.IO;
global using System.Threading.Tasks;

namespace RuneScape;

internal sealed class GoblinModel : ResourceLoader<RuneScapeMount>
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
		var rig = new GoblinRig( Host.Reader() );
		rig.Read();
		int count = rig.Parts.Count, faces = rig.Faces.Count;
		if ( faces > 4096 ) throw new InvalidDataException( "Goblin palette overflow" );
		var flesh = GameResource.Load<Surface>( "surfaces/flesh.surface" );
		var model = Model.Builder.WithName( Path ).WithSurface( "flesh" );
		var hitboxes = model.AddHitboxSet();
		var bones = new ModelBuilder.Bone[count];

		var bind = new Transform[count];
		for ( int i = 0; i < count; i++ )
		{
			var part = rig.Parts[i];
			int p = part.Parent;
			bind[i] = new Transform( rig.Center( part.Pivot ) );
			var center = rig.Center( part.Label ) - bind[i].Position;
			var half = part.Half * LumbridgeGoblin.Size;
			string name = $"part{i}";
			bones[i] = new ModelBuilder.Bone( name, p < 0 ? null : bones[p].Name, bind[i].Position, Rotation.Identity );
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

		var positions = rig.Positions;
		var skin = rig.Skin;

		// Sample the center of each face's palette entry.
		var pixels = new byte[64 * 64 * 4];
		var vertices = new Vertex[faces * 3];
		var indices = new int[vertices.Length];
		for ( int i = 0; i < faces; i++ )
		{
			var (a, b, c, color) = rig.Faces[i];
			pixels[i * 4] = Channel( color, 1.0 / 3 );
			pixels[i * 4 + 1] = Channel( color, 0 );
			pixels[i * 4 + 2] = Channel( color, -1.0 / 3 );
			pixels[i * 4 + 3] = 255;
			var normal = Vector3.Cross( positions[b] - positions[a], positions[c] - positions[a] ).Normal;
			for ( int j = 0; j < 3; j++ )
			{
				int k = j == 0 ? a : j == 1 ? b : c;
				indices[i * 3 + j] = i * 3 + j;
				vertices[i * 3 + j] = new Vertex
				{
					Position = positions[k], Normal = normal,
					UV = new Vector2( i % 64 + 0.5f, i / 64 + 0.5f ) / 64,
					Bones = new Color32( skin[k], 0, 0, 0 ), Weights = new Color32( 255, 0, 0, 0 )
				};
			}
		}
		var material = Material.Create( $"{Path}_skin.vmat", "standard" );
		material.Set( "g_tColor", Texture.Create( 64, 64 ).WithData( pixels ).Finish() );
		material.Set( "g_tNormal", Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 255 } ).Finish() );
		material.Set( "g_tRoughness", Texture.White );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		var mesh = new Mesh( material ) { Bounds = BBox.FromPositionAndSize( Vector3.Zero, 180 ) };
		mesh.CreateVertexBuffer( vertices.Length, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		model.AddMesh( mesh );


		var sample = new Transform[count];
		foreach ( var (name, id) in rig.Clips )
		{
			bool loop = name is "idle" or "walk";
			var animation = model.AddAnimation( name, 50 ).WithLooping( loop ).WithInterpolationDisabled( false );
			var (durations, poses) = rig.Sequence( id, name == "death" );
			int frames = poses.Length;

			// Expand variable-duration cache keys to a uniform timeline. Hold the last
			// non-looping pose so the death animation hands off at full size.
			for ( int f = 0; f < frames; f++ )
			{
				var next = poses[f + 1 < frames ? f + 1 : loop ? 0 : f];
				for ( int t = 0; t < durations[f]; t++ )
				{
					float fraction = (float)t / durations[f];
					for ( int i = 0; i < count; i++ )
						sample[i] = Transform.Lerp( poses[f][i], next[i], fraction, true );
					animation.AddFrame( sample );
				}
			}
		}
		return model.Create();
	}
}
