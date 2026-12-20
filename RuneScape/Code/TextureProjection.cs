namespace RuneScape;

// RT4 computes the projection in cache space, before scaling or mirroring.
internal sealed class TextureProjection
{
	readonly int kind, direction;
	readonly Vector3 x, y, z, scale, shift;
	readonly float period;
	Vector3 min = new(float.MaxValue), max = new(float.MinValue);

	public TextureProjection( int type, Buffer530 axes, Buffer530 sizes, Buffer530 yaw, Buffer530 directions, Buffer530 offsets )
	{
		kind = type;
		float p = (short)axes.Short(), m = (short)axes.Short()/32767f, n = (short)axes.Short();
		float a = sizes.Short(), b = sizes.Short(), c = sizes.Short();
		float angle = yaw.Byte()*MathF.Tau/256;
		direction = directions.Byte();
		float Offset() => (sbyte)offsets.Byte()/256f;
		shift = new Vector3(Offset(),type == 2 ? Offset() : 0,type == 2 ? Offset() : 0) + new Vector3(0.5f);
		period = type == 1 ? c/1024 : 1;
		float sx = (short)(int)a;
		static float Factor( float size ) => size == 0 ? 1 : 64/size;
		scale = type switch
		{
			1 => new(sx < 0 ? -sx/1024 : 1, Factor(b), sx > 0 ? sx/1024 : 1),
			2 => new(Factor(a),Factor(b),Factor(c)),
			_ => new Vector3(a,b,c)/1024
		};
		float length = MathF.Sqrt(p*p+n*n);
		if ( length == 0 && m == 0 ) m = 1;
		float u = length == 0 ? 0 : p/length, v = length == 0 ? 1 : -n/length;
		float s = -MathF.Sqrt(Math.Max(0,1-m*m)), t = 1-m;
		var right = new Vector3(m+v*v*t,u*s,u*v*t);
		y = new(-u*s,m,v*s);
		var forward = new Vector3(u*v*t,-v*s,m+u*u*t);
		x = right*MathF.Cos(angle)+forward*MathF.Sin(angle);
		z = forward*MathF.Cos(angle)-right*MathF.Sin(angle);
	}

	public void Include( Vector3 point )
	{
		min = Vector3.Min(min,point);
		max = Vector3.Max(max,point);
	}

	Vector3 Rotate( Vector3 p ) => new(Vector3.Dot(x,p),Vector3.Dot(y,p),Vector3.Dot(z,p));

	public Vector2[] Triangle( Vector3 a, Vector3 b, Vector3 c )
	{
		var center = (min+max)/2;
		center = new((int)center.x,(int)center.y,(int)center.z);
		var normal = Rotate(Vector3.Cross(b-a,c-a));
		float ax = Math.Abs(normal.x), ay = Math.Abs(normal.y), az = Math.Abs(normal.z);
		Vector2 Map( Vector3 point )
		{
			var p = Rotate(point-center)*scale;
			Vector2 uv;
			if ( kind == 2 )
			{
				if ( ay > ax && ay > az ) uv = new(p.x+shift.x,shift.z+(normal.y>0 ? -p.z : p.z));
				else if ( az > ax && az > ay ) uv = new(shift.x+(normal.z>0 ? -p.x : p.x),shift.y-p.y);
				else uv = new(shift.z+(normal.x>0 ? p.z : -p.z),shift.y-p.y);
			}
			else uv = new((MathF.Atan2(p.x,p.z)/MathF.Tau+0.5f)*period,
				shift.x+(kind == 1 ? p.y : MathF.Asin(Math.Clamp(p.Normal.y,-1,1))/MathF.PI));
			return direction switch { 1 => new(-uv.y,uv.x), 2 => -uv, 3 => new(uv.y,-uv.x), _ => uv };
		}
		Vector2[] result = [Map(a),Map(b),Map(c)];
		if ( kind != 2 && period > 0 )
		for ( int i = 1; i < 3; i++ )
		{
			var delta = result[i]-result[0];
			bool horizontal = (direction&1)==0;
			float d = horizontal ? delta.x : delta.y;
			if ( Math.Abs(d) > period/2 )
				result[i] -= (horizontal ? new Vector2(1,0) : new Vector2(0,1))*Math.Sign(d)*period;
		}
		return result;
	}
}
