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

	protected override object Load()
	{
		using var input = new BinaryReader( new MemoryStream( RuneScapeMount.Data( "goblin" ), false ) );
		Vector3 Vector() => LumbridgeGoblin.Size * new Vector3( input.ReadSingle(), input.ReadSingle(), input.ReadSingle() );
		if ( input.ReadUInt32() != 0x31424f47 ) throw new InvalidDataException();
		int count = input.ReadInt32(), bodies = input.ReadInt32(), points = input.ReadInt32(), faces = input.ReadInt32();
		var flesh = GameResource.Load<Surface>( "surfaces/flesh.surface" );
		var model = Model.Builder.WithName( Path ).WithSurface( "flesh" );
		var hitboxes = model.AddHitboxSet();
		var bones = new ModelBuilder.Bone[count];
		var parent = new int[count];
		var bind = new Transform[count];
		for ( int i = 0; i < count; i++ )
		{
			int p = parent[i] = input.ReadInt32();
			bind[i] = new Transform( Vector() );
			var center = Vector();
			var half = Vector();
			string name = $"part{i}";
			bones[i] = new ModelBuilder.Bone( name, p < 0 ? null : bones[p].Name, bind[i].Position, Rotation.Identity );
			if ( i >= bodies ) continue;
			hitboxes.AddBox( $"hit_{name}", name, new BBox( center - half, center + half ) ).WithSurface( "flesh" );
			var body = model.AddBody( i < 2 ? 5f : 1.5f, flesh, name ).SetBindPose( bind[i] ).SetDamping( 0.1f, 0.6f );
			body.AddBox( half, new Transform( center ) );
			if ( p >= 0 )
				model.AddBallJoint( i, p, Transform.Zero, bind[p].ToLocal( bind[i] ), false )
					.WithSwingLimit( 65 ).WithTwistLimit( -45, 45 );
		}
		model.AddBones( bones );
		model.WithMass( 26.5f );

		var positions = new Vector3[points];
		var skin = new byte[points];
		for ( int i = 0; i < points; i++ )
		{
			positions[i] = Vector();
			skin[i] = input.ReadByte();
		}

		// Sample the center of each face's palette entry.
		var pixels = new byte[64 * 64 * 4];
		var vertices = new Vertex[faces * 3];
		var indices = new int[vertices.Length];
		for ( int i = 0; i < faces; i++ )
		{
			int a = input.ReadUInt16(), b = input.ReadUInt16(), c = input.ReadUInt16();
			for ( int j = 0; j < 3; j++ ) pixels[i * 4 + j] = input.ReadByte();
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

		var world = new Transform[count];
		var sample = new Transform[count];
		foreach ( var name in new[] { "idle", "walk", "attack", "hurt", "death" } )
		{
			bool loop = name is "idle" or "walk";
			var animation = model.AddAnimation( name, 50 ).WithLooping( loop ).WithInterpolationDisabled( false );
			int frames = input.ReadUInt16();
			var poses = new Transform[frames][];
			var durations = new int[frames];
			for ( int f = 0; f < frames; f++ )
			{
				durations[f] = input.ReadUInt16();
				var local = poses[f] = new Transform[count];
				for ( int i = 0; i < count; i++ )
				{
					world[i] = new Transform( Vector(), Rotation.LookAt( Vector().Normal, Vector().Normal ) );
					local[i] = parent[i] < 0 ? world[i] : world[parent[i]].ToLocal( world[i] );
				}
			}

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
