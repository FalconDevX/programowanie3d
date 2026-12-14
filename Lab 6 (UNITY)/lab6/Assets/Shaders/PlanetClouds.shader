// Cloud layer of a background planet: alpha-blended, lit only by the level's star (see Planet.shader).
// On the night side the clouds go dark and thin out, so the city lights still show through.
Shader "Lab6/PlanetClouds"
{
    Properties
    {
        _BaseMap ("Clouds (alpha)", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _Haze ("Haze tint (fog colour)", Range(0, 1)) = 0.12
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" "RenderPipeline" = "HDRenderPipeline" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Back
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Lab6HD.hlsl"
            #include "PlanetCommon.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST, _BaseColor;
                float _Haze;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 n : TEXCOORD1; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
                o.uv = i.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
                o.n = TransformObjectToWorldNormal(i.normalOS);
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                float geo = dot(normalize(i.n), PlanetSunDir());
                float day = smoothstep(-0.06, 0.2, geo);
                float3 c = tex.rgb * PlanetSunColor() * saturate(geo * 0.85 + 0.15) * day;
                c = lerp(c, _Lab6FogColor.rgb * day, _Haze);
                return float4(c * GetCurrentExposureMultiplier(), tex.a * lerp(0.3, 1, day));
            }
            ENDHLSL
        }
    }
}
