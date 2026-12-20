global using Sandbox;
global using Sandbox.Mounting;
global using System;
global using System.IO;
global using System.Threading.Tasks;

namespace RuneScape;

internal sealed class CacheModel( int id, NpcDefinition npc = null, CatalogEntry entry = null ) : ResourceLoader<RuneScapeMount>
{
	[ConVar("rs.interpolate",ConVarFlags.Saved,Help="Interpolate cache animation keys on newly loaded models.")]
	public static bool Interpolate { get; set; } = true;

	internal static byte Channel( int hsl, double offset )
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
		if ( rig.Clips == null )
		{
			MakeMesh( rig, Host.Floors ).Build( model, Host.Materials, bounds );
			var half = bounds.Size * 0.5f;
			model.AddCollisionBox( new Vector3( Math.Max( half.x, 0.5f ), Math.Max( half.y, 0.5f ), Math.Max( half.z, 0.5f ) ),
				bounds.Center, Rotation.Identity );
			return model.Create();
		}

		bool actor = npc != null && !npc.ObjectNpc;
		if ( actor ) model.WithSurface( "flesh" );
		else model.AddCollisionBox(bounds.Size*0.5f,bounds.Center,Rotation.Identity);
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
			if ( !actor || i >= rig.Bodies ) continue;
			hitboxes.AddBox( $"hit_{name}", name, new BBox( center - half, center + half ) ).WithSurface( "flesh" );
			var body = model.AddBody( i < 2 ? 5f : 1.5f, flesh, name ).SetBindPose( bind[i] ).SetDamping( 0.1f, 0.6f );
			body.AddBox( half, new Transform( center ) );
			if ( p < 0 ) continue;
			var anchor = bind[p].ToLocal(bind[i]);
			if ( rig.Human && (i is 4 or 7 || i >= 11 && i < rig.Bodies) )
			{
				// The hinge's local X axis runs across the body. Opposite axes
				// keep flexion of the knees and elbows on opposite sides.
				var axis = Rotation.LookAt(i is 4 or 7 ? Vector3.Left : Vector3.Right);
				var hinge = model.AddHingeJoint(p,i,new Transform(anchor.Position,axis),new Transform(Vector3.Zero,axis),false);
				hinge.EnableTwistLimit = true;
				hinge.TwistLimit = new Vector2(0,i is 4 or 7 ? 130 : 145);
				hinge.Friction = 0.5f;
			}
			else
			{
				float swing = i switch { 1 => 22, 2 => 35, 5 or 8 => 25, 3 or 6 => 52, _ => 75 };
				model.AddBallJoint(i,p,Transform.Zero,anchor,false).WithSwingLimit(swing).WithTwistLimit(-25,25);
			}
		}
		model.AddBones( bones );
		model.WithMass( 26.5f );

		// Include animated poses in culling bounds. The source mesh can be a
		// small part positioned well away from its bind-space origin.
		var animationBounds = bounds;
		bool hasIdle = false;
		foreach ( var (name, sequence) in rig.Clips )
		{
			if ( name == "death" || sequence is < 0 or >= 65535 ) continue;
			try
			{
				var (ticks, poses) = rig.Sequence( sequence, name == "death" );
				if ( poses.Length == 0 || ticks.Sum() <= 0 ) continue;
				// AnimationBuilder uses a single frame rate. Keep the original clip
				// duration and let the engine interpolate the cache's key poses.
				int stride = ticks[0];
				foreach ( int duration in ticks )
				{
					int n = duration;
					while ( n>0 ) (stride,n) = (n,stride%n);
				}
				stride = Math.Max(1,stride);
				float rate = 50f/stride;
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
					.WithInterpolationDisabled( !Interpolate );
				for ( int frame = 0; frame < poses.Length; frame++ )
				{
					var pose = poses[frame];
					var next = poses[(frame+1)%poses.Length];
					for ( int t = 0; t < ticks[frame]; t+=stride )
					{
						if ( !Interpolate || ticks[frame] >= 50 || t == 0 || (frame+1 == poses.Length && name is not ("idle" or "walk")) )
						{
							animation.AddFrame(pose);
							continue;
						}
						var sample = new Transform[count];
						for ( int bone = 0; bone < count; bone++ )
							sample[bone] = Transform.Lerp(pose[bone],next[bone],t/(float)ticks[frame],true);
						animation.AddFrame(sample);
					}
				}
			}
			catch ( InvalidDataException e )
			{
				Log.Warning( $"Model {id}, sequence {sequence}: {e.Message}" );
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
		MakeMesh( rig, Host.Floors ).Build( model, Host.Materials, animationBounds );
		return model.Create();
	}

	internal static HdBatch MakeMesh( CacheRig rig, Floors floors )
	{
		int faces = rig.Faces.Count;
		var positions = rig.Positions;
		var skin = rig.Skin;

		var batch = new HdBatch();
		// Keep cache flat faces and sharp creases. Smooth only connected
		// triangles sharing a source vertex, including across palette seams.
		bool Smooth(int i) => !rig.Flat[i] || rig.Textures[i]==123 && rig.SourceModels[i] is 36792 or 36794 or 36796 or 36797 or 36799;
		var normals = new Vector3[faces];
		var adjacent = new List<int>[positions.Count];
		for ( int i = 0; i < faces; i++ )
		{
			var (a, b, c, _) = rig.Faces[i];
			normals[i] = Vector3.Cross( positions[b] - positions[a], positions[c] - positions[a] ).Normal;
			if ( !Smooth(i) ) continue;
			(adjacent[a] ??= new()).Add( i );
			(adjacent[b] ??= new()).Add( i );
			(adjacent[c] ??= new()).Add( i );
		}
		for ( int i = 0; i < faces; i++ )
		{
			var (a, b, c, color) = rig.Faces[i];
			int texture = rig.Textures[i];
			if ( SurfaceRules.Skip(rig.SourceModels[i]) || floors.Flipped.Contains(texture) ) continue;
			int source = rig.SourceModels[i];
			if ( texture==225 && source is 15265 or 15266 ) texture = -1;
			int alpha = rig.Alpha[i];
			if ( source==2318 ) alpha = 255-(int)((255-alpha)*0.35f);
			if ( source==36492 && texture==91 || source==38150 && texture is 91 or 139 or 167 ) alpha = 0;
			int material = alpha > 0 ? HdMaterial.BlendBase+texture+1 : texture;
			var target = batch.Buffer(material);
			batch.Mark(material,target.Count,rig.SourceModels[i]);
			var tint = Tint( color );
			if ( texture >= 0 && !SurfaceRules.Tint(source,texture) )
			{
				var rgb = floors.Modulate( texture,new Vector3(tint.x,tint.y,tint.z) );
				tint = new Vector4(rgb.x,rgb.y,rgb.z,1);
			}
			tint.w = (255-alpha)/255f;
			var (u,v,w) = rig.Mapping[i];
			var edge = positions[v] - positions[u];
			var side = positions[w] - positions[u];
			var cross = Vector3.Cross( edge,side );
			float length = cross.LengthSquared;
			for ( int j = 0; j < 3; j++ )
			{
				int k = j == 0 ? a : j == 1 ? b : c;
				var normal = normals[i];
				if ( Smooth(i) )
				{
					var sum = Vector3.Zero;
					foreach ( int other in adjacent[k] )
						if ( Vector3.Dot( normal, normals[other] ) >= 0.5f ) sum += normals[other];
					if ( !sum.IsNearlyZero() ) normal = sum.Normal;
				}
				var point = positions[k];
				var local = point-positions[u];
				Vector2 uv = default;
				if ( rig.Projected.TryGetValue(i,out var coords) ) uv = coords[j];
				else if ( texture >= 0 && length > 0 )
					uv = new Vector2( Vector3.Dot(Vector3.Cross(local,side),cross)/length,
						1-Vector3.Dot(Vector3.Cross(edge,local),cross)/length );
				target.Add( new HdVertex(point,normal,uv,tint,skin[k]) );
			}
			if ( source==36462 || source==36543 && texture==63 || texture==8 && source is 1570 or 1637 or 8040 or 8157 )
				batch.ReverseFace(material);
		}
		batch.Stitch();
		return batch;
	}

	internal static Vector4 Tint( int color ) => new(
		MathF.Pow(Channel(color,1.0/3)/255f,2.2f), MathF.Pow(Channel(color,0)/255f,2.2f),
		MathF.Pow(Channel(color,-1.0/3)/255f,2.2f),1 );
}
