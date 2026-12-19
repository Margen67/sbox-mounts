// HEADER: Description = "RT4 clear color";
#include "sbox/pass.slangh"
Mode( Forward );
#include "sbox/system.slangh"
#include "sbox/shading.slangh"
#include "sbox/math.slangh"
#include "sbox/sky.slangh"
struct VertexInput { float4 vPositionOs : POSITION < Semantic( PosXyz ); >; };
struct PixelInput { float4 vPositionPs : SV_Position; };
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput o;
	o.vPositionPs = Position3WsToPs( g_vCameraPositionWs + v.vPositionOs.xyz * (g_flNearPlane + g_flFarPlane) );
	return o;
}
BoolAttribute( sky, true );
float3 g_vHorizon < Default3( 1, 1, 1 ); >;
RenderState( CullMode, BACK );
RenderState( DepthWriteEnable, false );
RenderState( DepthFunc, GREATER_EQUAL );
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	return float4( g_vHorizon, 1 );
}
