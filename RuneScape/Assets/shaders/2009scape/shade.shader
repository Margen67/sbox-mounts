// HEADER: Description = "2009Scape HD surfaces";
#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Feature( F_ALPHA_TEST, 0..1, "Cutout" );
Feature( F_TRANSLUCENT, 0..1, "Translucent" );
Feature( F_GROUND_BLEND, 0..1, "Terrain blend" );
Feature( F_WATERFALL, 0..1, "Waterfall" );
Feature( F_ANIMATED_ALPHA, 0..1, "Animated opacity" );
Feature( F_WATER_SURFACE, 0..1, "Water" );
Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#define CUSTOM_MATERIAL_INPUTS
#define VS_INPUT_HAS_TANGENT_BASIS 0
StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
#include "sbox/shared.slangh"
struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vImage : TEXCOORD5 < Semantic( None ); >;
	float4 vSurface : TEXCOORD4 < Semantic( None ); >;
};
struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vSurface : TEXCOORD14;
	nointerpolation float3 vImage : TEXCOORD15;
};
#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"
float g_flLayer < Default( 0 ); >;
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.vSurface = float4(pow(saturate(v.vSurface.rgb),2.2),v.vSurface.a);
	i.vImage = v.vImage.xyz;
	i = FinalizeVertex( i );
	i.vPositionPs.z += (g_flLayer + v.vImage.w) * 0.000002 * i.vPositionPs.w;
	return i;
}
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
StaticCombo( S_WATER_SURFACE, F_WATER_SURFACE, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_GROUND_BLEND, F_GROUND_BLEND, Sys( ALL ) );
StaticCombo( S_WATERFALL, F_WATERFALL, Sys( ALL ) );
StaticCombo( S_ANIMATED_ALPHA, F_ANIMATED_ALPHA, Sys( ALL ) );
#include "sbox/pixel.slangh"
#if S_ANIMATED_ALPHA
CreateInputTexture2D( OpacityTrack, Linear, 8, "None", "_track", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tRSOpacity < Channel( RGBA, Box( OpacityTrack ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
float2 g_vRSOpacity < Default2( 1, 0 ); >;
#endif
Texture2D g_tRSWaterField < Attribute("RSWaterField"); >;
float g_flRSInterpolate < Attribute("RSInterpolate"); Default( 1 ); >;
float2 g_vRSFogRange < Attribute("RSFogRange"); Default2(0,0); >;
float4 g_vRSWaterGrid < Attribute("RSWaterGrid"); Default4(0,0,0,0); >;
SamplerState g_sRSWrap < Filter( ANISOTROPIC ); MaxAniso( 16 ); AddressU( WRAP ); AddressV( WRAP ); >;

#if S_TRANSLUCENT
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
#if S_GROUND_BLEND
RenderState( DepthWriteEnable, false );
#else
RenderState( DepthWriteEnable, true );
#endif
#endif
#if S_WATER_SURFACE || S_WATERFALL
float g_flRSUnit < Default( 1 ); >;
CreateInputTexture2D( Ridged, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
Texture2D g_tRidged < Channel( RGBA, Box( Ridged ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
float4 WaterSlice(float2 uv,float frame)
{
	float2 coord = float2(uv.x,(frac(uv.y)*64+1+66*fmod(frame,64.0))/4224.0);
	float4 value = g_tRidged.SampleGrad(g_sRSWrap,coord,ddx(uv)*float2(1,1.0/66.0),ddy(uv)*float2(1,1.0/66.0));
	return value;
}
#endif
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float clock = g_flRSInterpolate > 0 ? g_flTime : floor(g_flTime*50.0)/50.0;
	float2 uv = i.vTextureCoords.xy;
	#if !S_WATERFALL
		uv += clock*i.vImage.yz;
	#endif
	float4 texel = 1.0.xxxx;
	#if !S_WATER_SURFACE
	if ( i.vImage.x >= 0 )
		texel = Bindless::GetTexture2DSrgb(int(i.vImage.x)).Sample( g_sRSWrap, uv );
	#endif
	Material m = Material::Init();
	m.Albedo = texel.rgb * i.vSurface.rgb * i.vVertexColor.rgb;
	#if S_WATER_SURFACE
		// WaterMaterialRenderer advances by 0.005 per client cycle (50 Hz).
		float frame = clock * 16.0;
		float4 noise = lerp(WaterSlice(uv,floor(frame)),WaterSlice(uv,floor(frame)+1),frac(frame));
		m.Albedo = 2.0 * (i.vSurface.rgb + noise.rgb);
	#endif
	m.Normal = normalize( i.vNormalWs );
	#if S_ANIMATED_ALPHA
		float tick = fmod(clock*50.0,g_vRSOpacity.x);
		int row = int(round(i.vSurface.a*255.0));
		float a = g_tRSOpacity.Load(int3(int(tick),row,0)).a;
		float b = g_tRSOpacity.Load(int3((int(tick)+1)%int(g_vRSOpacity.x),row,0)).a;
		m.Opacity = lerp(a,b,frac(tick)*g_vRSOpacity.y)*texel.a*i.vVertexColor.a;
	#else
		m.Opacity = i.vSurface.a * i.vVertexColor.a;
		#if S_TRANSLUCENT && !S_WATER_SURFACE && !S_WATERFALL && !S_GROUND_BLEND
			m.Opacity *= texel.a;
		#endif
	#endif
	#if S_WATERFALL
		uint flags = uint(i.vImage.y);
		float3 pos = (i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz)/g_flRSUnit;
		float2 coord = float2((flags & 128) ? pos.y : -pos.x,-pos.z)/((flags & 64) ? 1024.0 : 2048.0);
		coord.y -= clock*0.5*((flags & 3)+1);
		float phase = clock*32.0*(((flags>>3)&3)+1);
		float4 flow = lerp(WaterSlice(coord,floor(phase)),WaterSlice(coord,floor(phase)+1),frac(phase));
		m.Albedo *= flow.rgb;
		m.Opacity *= flow.a*texel.a;
	#endif
	#if S_ALPHA_TEST
		if ( texel.a <= 0 ) discard;
		m.Opacity *= texel.a;
	#endif
	m.Roughness = 1;
	m.Metalness = 0;
	m.AmbientOcclusion = 1;
	#if S_TRANSLUCENT
		if ( m.Opacity <= 0.0 ) discard;
	#endif
	float4 shaded = ShadingModelStandard::Shade( i, m );
	#if !S_WATER_SURFACE
	float3 world = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	float2 tile = floor( float2(world.y,-world.x)*g_vRSWaterGrid.z + g_vRSWaterGrid.xy );
	if ( all(tile>=0) && all(tile<g_vRSWaterGrid.w) )
	{
		float4 column = g_tRSWaterField.Load(int3(tile,0));
		float depth = column.x-world.z;
		if ( column.w>0 && depth>0 && world.z>=column.y-2 )
		{
			uint color = uint(column.z);
			float3 tint = pow(float3(color>>16,(color>>8)&255,color&255)/255.0,2.2);
			float visibility = g_vRSFogRange.y>0 ? saturate((g_vRSFogRange.y-length(i.vPositionWithOffsetWs))/max(1.0,g_vRSFogRange.y-g_vRSFogRange.x)) : 1.0;
			shaded.rgb = lerp(shaded.rgb,2.0*tint,visibility*(1.0-exp(-depth/24.0)));
		}
	}
	#endif
	#if S_TRANSLUCENT
		shaded.a = m.Opacity;
	#endif
	return shaded;
}
#endif
