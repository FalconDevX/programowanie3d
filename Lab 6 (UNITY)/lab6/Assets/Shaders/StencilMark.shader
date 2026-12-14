// Invisible second pass over far-away scenery (the Star Destroyers by the planet): draws nothing, only tags its
// pixels with stencil user bit 0 - the full-screen distance haze (Lab6/Fog) skips them, like the planets.
// Runs in the opaque forward pass, after the depth prepass, so LEqual hits exactly the visible surface.
Shader "Lab6/StencilMark"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry+10" "RenderPipeline" = "HDRenderPipeline" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            ZWrite Off
            ZTest LEqual
            ColorMask 0
            Cull Back
            Stencil { Ref 64 WriteMask 64 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Lab6HD.hlsl"
            float4 vert(float4 positionOS : POSITION) : SV_POSITION { return TransformWorldToHClip(TransformObjectToWorld(positionOS.xyz)); }
            float4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
