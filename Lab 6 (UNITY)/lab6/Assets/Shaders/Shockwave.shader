// Proton torpedo shockwave: an expanding sphere of energy - a hot, bright blue rim where you look across its
// surface (Fresnel), a dark, mottled plasma inside (animated 3D noise), fading out as it reaches full size.
// Additive, drawn from both sides (it still reads when the camera is inside it). Driven by Shockwave.cs.
Shader "Lab6/Shockwave"
{
    Properties
    {
        [HDR] _RimColor ("Rim colour", Color) = (0.25, 0.85, 2.4, 1)
        [HDR] _InnerColor ("Plasma colour", Color) = (0.05, 0.25, 0.75, 1)
        _RimPower ("Rim sharpness", Range(1, 16)) = 5
        _NoiseScale ("Plasma grain", Float) = 0.35
        _Fade ("Fade (0 = gone)", Range(0, 1)) = 1
        _Radius ("Current radius (m)", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "RenderPipeline" = "HDRenderPipeline" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Lab6HD.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _RimColor, _InnerColor;
                float _RimPower, _NoiseScale, _Fade, _Radius;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 n : TEXCOORD0; float3 rws : TEXCOORD1; float3 os : TEXCOORD2; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 ws = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(ws);
                o.n = TransformObjectToWorldNormal(i.normalOS);
                o.rws = ws;
                o.os = i.positionOS.xyz;
                return o;
            }

            float hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }
            float vnoise(float3 p)
            {
                float3 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(lerp(hash(i), hash(i + float3(1,0,0)), f.x), lerp(hash(i + float3(0,1,0)), hash(i + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(hash(i + float3(0,0,1)), hash(i + float3(1,0,1)), f.x), lerp(hash(i + float3(0,1,1)), hash(i + float3(1,1,1)), f.x), f.y), f.z);
            }
            float fbm(float3 p)
            {
                float v = 0, a = 0.5;
                for (int k = 0; k < 5; k++) { v += a * vnoise(p); p = p * 2.07 + 5.3; a *= 0.5; }
                return v;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.n);
                float3 v = normalize(-i.rws);
                float ndv = abs(dot(n, v));
                float rim = pow(1 - ndv, _RimPower);
                // plasma: world-size grain (the same cells whatever the radius), slowly boiling
                float3 p = i.os * _Radius * _NoiseScale + _Time.y * float3(0.6, 0.9, -0.4);
                float q = fbm(p + fbm(p * 0.5) * 2.0);
                float blotch = smoothstep(0.35, 0.75, q);
                // darker towards the middle of the disc, as in a sphere of thin glowing gas
                float3 c = _InnerColor.rgb * blotch * (0.25 + 0.75 * (1 - ndv))
                         + _RimColor.rgb * (rim * 3 + pow(1 - ndv, 1.5) * 0.25);
                c *= _Fade;
                return float4(c * GetCurrentExposureMultiplier(), 1);
            }
            ENDHLSL
        }
    }
}
