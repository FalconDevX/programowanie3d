// Additive HDR glow - engines, lasers, explosions, pickups. Supports vertex colour (particles, trails)
// and an optional Fresnel effect (glowing rim - planet atmosphere, halos).
Shader "Lab6/Glow"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        [HDR] _Color ("Colour (HDR)", Color) = (1, 0.5, 0.2, 1)
        _Fresnel ("Fresnel (0 = off)", Range(0, 8)) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _Color;
                float _Fresnel;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; float3 n : TEXCOORD1; float3 v : TEXCOORD2; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 ws = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(ws);
                o.color = i.color;
                o.uv = TRANSFORM_TEX(i.uv, _MainTex);
                o.n = TransformObjectToWorldNormal(i.normalOS);
                o.v = GetWorldSpaceViewDir(ws);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                float3 c = t.rgb * t.a * _Color.rgb * _Color.a * i.color.rgb * i.color.a;
                if (_Fresnel > 0)
                {
                    float f = 1 - saturate(abs(dot(normalize(i.n), normalize(i.v))));
                    c *= pow(f, _Fresnel);
                }
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
