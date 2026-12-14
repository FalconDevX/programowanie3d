// Additive light for the hologram projector (beam cones, base glow) - rendered into the hologram's render
// texture by its own camera. HDRP version (the HUD image showing that texture uses Lab6/HoloUI).
Shader "Lab6/HoloBeam"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Colour", Color) = (0.4, 0.85, 1.2, 1)
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" "RenderPipeline" = "HDRenderPipeline" }
        Blend One One
        ZWrite Off
        ZTest [_ZTest]
        Cull Off
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "../../Shaders/Lab6HD.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _Color;
            CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; float4 col : COLOR; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 col : COLOR; };
            V vert(A a)
            {
                V o;
                o.pos = TransformObjectToHClip(a.pos.xyz);
                o.uv = a.uv * _MainTex_ST.xy + _MainTex_ST.zw;
                o.col = a.col;
                return o;
            }
            float4 frag(V i) : SV_Target
            {
                float4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                float3 c = t.rgb * _Color.rgb * i.col.rgb * i.col.a * _Color.a;
                return float4(c, saturate(max(c.r, max(c.g, c.b))));
            }
            ENDHLSL
        }
    }
}
