// HEADER: Description = "2009Scape HD surfaces";
#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Feature( F_ALPHA_TEST, 0..1, "Cutout" );
Feature( F_TRANSLUCENT, 0..1, "Translucent" );
Feature( F_WATER_SURFACE, 0..1, "Water" );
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
float3 g_vRSSun < Attribute("RSSun"); Default3(0,0,0); >;
float g_flLayer < Default( 0 ); >;
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.vSurface = v.vSurface;
	i.vSurface.rgb *= 1.0 + 0.22 * dot(i.vNormalWs,g_vRSSun);
	i = FinalizeVertex( i );
	i.vPositionPs.z += g_flLayer * 0.000001 * i.vPositionPs.w;
	return i;
}
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
StaticCombo( S_WATER_SURFACE, F_WATER_SURFACE, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
#include "sbox/pixel.slangh"
Texture2D g_tRSWaterField < Attribute("RSWaterField"); >;
float4 g_vRSWaterGrid < Attribute("RSWaterGrid"); Default4(0,0,0,0); >;
float2 g_vScroll < Default2( 0, 0 ); >;
float2 g_vRSTextureMix < Attribute( "RSTextureMix" ); Default2( 1, 0 ); >;
SamplerState g_sRSWrap < Filter( ANISOTROPIC ); MaxAniso( 16 ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;

#if S_TRANSLUCENT
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthWriteEnable, S_WATER_SURFACE ? true : false );
#endif
#if S_WATER_SURFACE
CreateInputTexture2D( Ridged, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
Texture2D g_tRidged < Channel( RGBA, Box( Ridged ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
float4 WaterSlice(float2 uv,float frame)
{
	float2 coord = float2(uv.x,(frac(uv.y)*64+1+66*fmod(frame,64.0))/4224.0);
	float4 value = g_tRidged.SampleGrad(g_sRSWrap,coord,ddx(uv)*float2(1,1.0/66.0),ddy(uv)*float2(1,1.0/66.0));
	if ( g_vRSTextureMix.y > 0 )
		value = lerp(value,g_tRidged.SampleLevel(g_sPointWrap,coord,0),g_vRSTextureMix.y);
	return value;
}
#endif
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy + g_flTime*g_vScroll;
	float4 texel = g_tColor.Sample( g_sRSWrap, uv );
	texel.rgb = lerp( 1.0.xxx, texel.rgb, g_vRSTextureMix.x );
	if ( g_vRSTextureMix.y > 0 )
		texel.rgb = lerp( texel.rgb, g_tColor.Sample( g_sPointWrap, uv ).rgb, g_vRSTextureMix.y );
	Material m = Material::Init();
	m.Albedo = texel.rgb * i.vSurface.rgb * i.vVertexColor.rgb;
	#if S_WATER_SURFACE
		// WaterMaterialRenderer advances by 0.005 per client cycle (50 Hz).
		float frame = g_flTime * 16.0;
		float4 noise = lerp(WaterSlice(uv,floor(frame)),WaterSlice(uv,floor(frame)+1),frac(frame));
		m.Albedo = 2.0 * (i.vSurface.rgb + noise.rgb * g_vRSTextureMix.x);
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
	#if !S_WATER_SURFACE
	float2 tile = floor( float2(i.vPositionWs.y,-i.vPositionWs.x)*g_vRSWaterGrid.z + g_vRSWaterGrid.xy );
	if ( all(tile>=0) && all(tile<g_vRSWaterGrid.w) )
	{
		float4 column = g_tRSWaterField.Load(int3(tile,0));
		float depth = column.x-i.vPositionWs.z;
		if ( column.w>0 && depth>0 && i.vPositionWs.z>=column.y-2 )
		{
			uint color = uint(column.z);
			float3 tint = pow(float3(color>>16,(color>>8)&255,color&255)/255.0,2.2);
			shaded.rgb = lerp(shaded.rgb,2.0*tint,1.0-exp(-depth/52.0));
		}
	}
	#endif
	#if S_TRANSLUCENT
		shaded.a = m.Opacity;
	#endif
	return shaded;
}
#endif
