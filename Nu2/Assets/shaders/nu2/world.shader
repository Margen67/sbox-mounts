import sbox.surface.v1;

public struct Layer { float3 UvAlpha; }

public struct NuVertex
{
	float3 Position : POSITION;
	float3 Normal : NORMAL;
	float4 Tangent : TANGENT;
	float2 Uv : TEXCOORD0;
	float4 Color : COLOR0;
	float4 LayerUv : TEXCOORD1;
}

[Features( FeatureSet.None )]
public struct NuSurface : ISurface
{
	typealias VertexInput = NuVertex;
	typealias Varyings = Layer;

	[Feature, Range( 0, 2 ), BlendMap( BlendMode.Opaque, BlendMode.Alpha, BlendMode.Additive )] int Blending;
	[Feature, AlphaTest] bool Cutout;
	[Sampler( Filter.Trilinear, Address.Wrap )] SamplerState Trilinear;
	Texture2D Diffuse;
	Texture2D Overlay;
	Texture2D Bump;
	Texture2D Specular;
	Texture2D Lights;
	float4 Tint;
	float3 SpecTint;
	float4 Params;
	int Flags;
	int LightCount;

	public SurfaceVertex BuildVertex( VertexInput v, VertexStageInput s, out Varyings values )
	{
		SurfaceVertex o = {};
		o.Position = mul( s.ObjectToWorld, float4( v.Position, 1 ) );
		float3x3 m = (float3x3)s.ObjectToWorld;
		o.Normal = normalize( mul( m, v.Normal ) );
		o.TangentU = normalize( mul( m, v.Tangent.xyz ) );
		o.TangentV = cross( o.Normal, o.TangentU ) * v.Tangent.w;
		o.VertexTint = v.Color * (255.0 / 127.0);
		o.Uv = v.Uv;
		values.UvAlpha = v.LayerUv.xyz;
		return o;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 base = i.Sample( Diffuse, i.Uv, Trilinear ) * Tint;
		if ( (Flags & 96) != 0 )
		{
			float4 layer = i.Sample( Overlay, i.Varyings.UvAlpha.xy, Trilinear );
			float weight = layer.a * i.Varyings.UvAlpha.z;
			base.rgb = (Flags & 64) != 0 ? base.rgb + layer.rgb * weight : lerp( base.rgb, layer.rgb, weight );
		}
		base *= i.VertexTint;
		float3 n = i.Normal;
		if ( (Flags & 1) != 0 )
		{
			float4 bump = i.Sample( Bump, i.Uv, Trilinear );
			float3 ts = ((Flags & 2) != 0 ? bump.agb : bump.rgb) * 2 - 1;
			n = normalize( ts.x * i.TangentU + ts.y * i.TangentV + ts.z * n );
		}
		float3 diffuse = 0, spec = 0;
		if ( (Flags & 4) != 0 ) diffuse = 1;
		for ( int j = 0; j < LightCount; j++ )
		{
			float4 source = Lights.Load( int3( 0, j, 0 ) );
			float4 color = Lights.Load( int3( 1, j, 0 ) );
			if ( color.a < 0 )
			{
				if ( (Flags & 4) == 0 ) diffuse += color.rgb;
				continue;
			}
			float3 l = source.xyz;
			if ( source.w > 0 )
			{
				l -= i.Position;
				float distance = length( l );
				if ( distance >= source.w || distance == 0 ) continue;
				if ( distance > color.a ) color.rgb *= (source.w - distance) / (source.w - color.a);
				l = normalize( l );
			}
			if ( (Flags & 4) == 0 ) diffuse += color.rgb * saturate( dot( n, l ) );
			if ( (Flags & 8) != 0 )
				spec += color.rgb * pow( saturate( dot( i.View, reflect( -l, n ) ) ), Params.y ) * Params.z;
		}
		if ( (Flags & 16) != 0 ) spec *= i.Sample( Specular, i.Uv, Trilinear ).rgb;
		else spec *= SpecTint;
		o.Albedo = SrgbGammaToLinear( base.rgb * diffuse + spec );
		o.Unlit = true;
		o.Fog = false;
		o.Opacity = base.a;
		if ( Cutout )
		{
			o.AlphaTestReference = Params.x;
			o.Coverage = base.a < Params.x ? 0.0 : 1.0;
		}
	}
}
