// Atmosphere shell around a background planet (additive). Glows at the limb only on the side the star lights,
// plus a thin bright ring when the star is behind the planet (forward scattering) - instead of the old even halo.
// _Color keeps the name of Lab6/Glow, which the editor tools and ShatteredPlanet set.
Shader "Lab6/PlanetAtmosphere"
{
    Properties
    {
        [HDR] _Color ("Air colour (HDR)", Color) = (0.4, 0.6, 1.3, 1)
        _Falloff ("Rim falloff", Range(1, 12)) = 4
        _Scatter ("Back-light ring when the star is behind", Range(0, 4)) = 1.5
        _Inner ("Planet radius / shell radius", Range(0.5, 1)) = 0.9825
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "HDRenderPipeline" "IgnoreProjector" = "True" }
        Blend One One
        ZWrite Off
        Cull Front     // the far inner side of the shell: a ring around the disc, nothing over its face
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

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Falloff, _Scatter, _Inner;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 n : TEXCOORD0; float3 v : TEXCOORD1; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 ws = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(ws);
                o.n = -TransformObjectToWorldNormal(i.normalOS);   // inner side: flip towards the viewer
                o.v = GetWorldSpaceViewDir(ws);
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.n), v = normalize(i.v), l = PlanetSunDir();
                float edge = 1 - saturate(abs(dot(n, v)));
                // a thin air layer hugging the planet: brightest right at the planet's limb (t = 0), thinning out
                // exponentially towards the top of the shell (t = 1) - no detached band floating above the edge
                float e0 = 1 - sqrt(saturate(1 - _Inner * _Inner));   // 'edge' where the view ray grazes the surface
                float t = saturate((edge - e0) / max(1e-3, 1 - e0));
                float rim = exp(-t * _Falloff * 1.2) * saturate((1 - t) * 6);
                float lit = smoothstep(-0.3, 0.45, dot(-n, l));           // outward normal of the limb vs the star
                float behind = pow(saturate(dot(-v, l)), 6) * _Scatter;   // star behind the planet -> glowing ring
                float3 c = _Color.rgb * _Color.a * rim * (lit + behind) * (PlanetSunColor() / 1.6);
                return float4(c * GetCurrentExposureMultiplier(), 1);
            }
            ENDHLSL
        }
    }
}
