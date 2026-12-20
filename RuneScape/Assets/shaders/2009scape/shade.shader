// HEADER: Description = "2009Scape HD surfaces";
#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Feature( F_ALPHA_TEST, 0..1, "Cutout" );
Feature( F_TRANSLUCENT, 0..1, "Water" );
Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#define CUSTOM_MATERIAL_INPUTS
StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
#include "sbox/shared.slangh"
struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vSurface : TEXCOORD4 < Semantic( None ); >;
};
struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vSurface : TEXCOORD14;
};
#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"
float g_flLayer < Default( 0 ); >;
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.vSurface = v.vSurface;
	i = FinalizeVertex( i );
	i.vPositionPs.z += g_flLayer * 0.000001 * i.vPositionPs.w;
	return i;
}
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
#include "sbox/pixel.slangh"
float4 g_vRSWater < Attribute( "RSWater" ); Default4( 0, 0, 0, 0 ); >;
float2 g_vScroll < Default2( 0, 0 ); >;
SamplerState g_sWrap < Filter( MIN_MAG_MIP_LINEAR ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

#if S_TRANSLUCENT
float g_flWater < Default( 0 ); >;
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthWriteEnable, false );
CreateInputTexture2D( Ridged, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
Texture2D g_tRidged < Channel( RGBA, Box( Ridged ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
float4 WaterSlice( float2 uv, float frame )
{
	float2 coord = float2( uv.x, (frac(uv.y)*63.0+0.5+64.0*fmod(frame,64.0))/4096.0 );
	return g_tRidged.SampleLevel( g_sWrap, coord, 0 );
}
#endif
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy + g_flTime*g_vScroll;
	float4 texel = g_tColor.Sample( g_sWrap, uv );
	Material m = Material::Init();
	m.Albedo = texel.rgb * i.vSurface.rgb * i.vVertexColor.rgb;
	#if S_TRANSLUCENT
		// WaterMaterialRenderer advances by 0.005 per client cycle (50 Hz).
		float frame = g_flTime * 16.0;
		float4 noise = lerp( WaterSlice( uv, floor(frame) ), WaterSlice( uv, floor(frame)+1 ), frac(frame) );
		if ( g_flWater > 0.5 ) m.Albedo = 2.0 * (i.vSurface.rgb + noise.rgb);
	#endif
	m.Normal = normalize( i.vNormalWs );
	m.Opacity = i.vSurface.a * i.vVertexColor.a;
	#if S_ALPHA_TEST
		if ( texel.a <= 0 ) discard;
		m.Opacity *= texel.a;
	#endif
	m.Roughness = 1;
	m.Metalness = 0;
	m.AmbientOcclusion = 1;
	float4 shaded = ShadingModelStandard::Shade( i, m );
	if ( any(g_vRSWater.rgb > 0) && i.vPositionWs.z < g_vRSWater.w )
	{
		float distanceInWater = length(i.vPositionWs - g_vCameraPositionWs.xyz);
		shaded.rgb = lerp(shaded.rgb, 2.0*g_vRSWater.rgb, 1.0-exp(-distanceInWater/120.0));
	}
	#if S_TRANSLUCENT
		shaded.a = m.Opacity;
	#endif
	return shaded;
}
#endif
