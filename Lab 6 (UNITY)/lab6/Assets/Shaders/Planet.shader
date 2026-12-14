// Background planet surface. Lit ONLY by the level's star (global _PlanetSunDir / _PlanetSunColor, set by
// Atmosphere): soft terminator, near-black night side, city lights / lava glow on the night side, a thin
// sun-lit rim of air. Ignores the scene's ambient, fill light and distance fog - with them the whole disc came out
// evenly washed (the planet sits ~1.7 km away, where the field's fog is total); a light fixed haze tint stays.
// Property names match URP Lit (_BaseMap, _BaseColor, _BumpMap, _EmissionMap...) so the editor tools keep working.
// HDRP version: writes depth in the prepass (it blocks the light shafts) and tags the stencil user bit 0, which
// the full-screen haze pass (Lab6/Fog) skips.
Shader "Lab6/Planet"
{
    Properties
    {
        _BaseMap ("Albedo", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        [Normal] _BumpMap ("Normal map", 2D) = "bump" {}
        _BumpScale ("Normal strength", Float) = 1
        _EmissionMap ("Emission (night lights / lava)", 2D) = "black" {}
        [HDR] _EmissionColor ("Emission colour", Color) = (0, 0, 0, 1)
        _NightOnly ("Emission only on the night side", Range(0, 1)) = 1
        _Smoothness ("Specular glint", Range(0, 1)) = 0.1
        _Ambient ("Night-side ambient", Range(0, 0.2)) = 0.012
        [HDR] _RimColor ("Sun-lit rim of air", Color) = (0.4, 0.6, 1, 1)
        _Haze ("Haze tint (fog colour)", Range(0, 1)) = 0.12
    }

    HLSLINCLUDE
    #pragma target 4.5
    #include "Lab6HD.hlsl"
    #include "PlanetCommon.hlsl"

    TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
    TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
    TEXTURE2D(_EmissionMap); SAMPLER(sampler_EmissionMap);
    CBUFFER_START(UnityPerMaterial)
        float4 _BaseMap_ST, _BaseColor, _EmissionColor, _RimColor;
        float _BumpScale, _NightOnly, _Smoothness, _Ambient, _Haze;
    CBUFFER_END
    ENDHLSL

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "HDRenderPipeline" }

        Pass
        {
            Name "DepthForwardOnly"
            Tags { "LightMode" = "DepthForwardOnly" }
            ZWrite On
            ColorMask 0
            Stencil { Ref 64 WriteMask 64 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma vertex vertDepth
            #pragma fragment fragDepth
            float4 vertDepth(float4 positionOS : POSITION) : SV_POSITION { return TransformObjectToHClip(positionOS.xyz); }
            void fragDepth() { }
            ENDHLSL
        }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            ZWrite On
            ZTest LEqual
            Stencil { Ref 64 WriteMask 64 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 tangentOS : TANGENT; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 n : TEXCOORD1; float4 t : TEXCOORD2; float3 v : TEXCOORD3; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 ws = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(ws);
                o.uv = i.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
                o.n = TransformObjectToWorldNormal(i.normalOS);
                o.t = float4(TransformObjectToWorldDir(i.tangentOS.xyz), i.tangentOS.w * GetOddNegativeScale());
                o.v = GetWorldSpaceViewDir(ws);
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 ng = normalize(i.n);
                float3 t = normalize(i.t.xyz - ng * dot(i.t.xyz, ng));
                float3 b = cross(ng, t) * i.t.w;
                float3 nt = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv), _BumpScale);
                float3 n = normalize(t * nt.x + b * nt.y + ng * nt.z);
                float3 v = normalize(i.v);
                float3 l = PlanetSunDir();

                float geo = dot(ng, l);                          // the sphere's own light / shadow side
                float day = smoothstep(-0.06, 0.18, geo);        // soft terminator
                float diff = saturate(dot(n, l)) * smoothstep(-0.12, 0.08, geo);   // relief only where lit

                float3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb;
                float3 sun = PlanetSunColor();
                float3 c = albedo * (sun * diff + _Ambient);
                float3 h = normalize(l + v);
                c += sun * pow(saturate(dot(n, h)), 80) * _Smoothness * day;

                float3 em = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, i.uv).rgb * _EmissionColor.rgb;
                c += em * lerp(1, 1 - day, _NightOnly);

                // air at the limb, only where the sun reaches it (warmer near the terminator)
                float rim = pow(1 - saturate(dot(ng, v)), 3);
                c += _RimColor.rgb * rim * smoothstep(-0.25, 0.35, geo);

                c = lerp(c, _Lab6FogColor.rgb * day, _Haze);
                return float4(c * GetCurrentExposureMultiplier(), 1);
            }
            ENDHLSL
        }
    }
}
