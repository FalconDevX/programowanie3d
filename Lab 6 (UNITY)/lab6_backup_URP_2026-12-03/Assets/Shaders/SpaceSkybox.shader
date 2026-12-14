// Space skybox: nebula from an equirectangular panorama + crisp procedural stars computed in the shader
// (stars stay sharp at any resolution, so the nebula texture can be small).
Shader "Lab6/SpaceSkybox"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("Nebula (equirect)", 2D) = "black" {}
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Exposure ("Nebula exposure", Range(0, 8)) = 1.4
        _Rotation ("Rotation", Range(0, 360)) = 0
        _StarDensity ("Star density", Range(0, 1)) = 0.35
        _StarBrightness ("Star brightness", Range(0, 20)) = 6
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4 _Tint;
            float _Exposure, _Rotation, _StarDensity, _StarBrightness;

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                float a = radians(_Rotation);
                float s = sin(a), c = cos(a);
                float3 p = i.positionOS.xyz;
                o.dir = float3(c * p.x - s * p.z, p.y, s * p.x + c * p.z);
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
                return o;
            }

            float3 hash33(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            // one star layer: a random point in every cell of a 3D grid
            float3 stars(float3 d, float scale, float density, float size)
            {
                float3 p = d * scale;
                float3 cell = floor(p);
                float3 f = p - cell;
                float3 h = hash33(cell);
                if (h.x > density) return 0;
                float3 sp = hash33(cell + 17.0) * 0.8 + 0.1;
                float dist = length(f - sp);
                float px = fwidth(p.x) + fwidth(p.y);           // pixel size in cell units
                float r = size * (0.4 + h.y) + px * 0.6;
                float b = saturate(1 - dist / r);
                b = b * b * (0.3 + 0.7 * h.z) * saturate(size / max(r, 1e-4) * 1.5);
                // star colour: from bluish to orange
                float3 col = lerp(float3(0.7, 0.8, 1.0), float3(1.0, 0.85, 0.65), h.y);
                return col * b;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float2 uv = float2(atan2(d.x, d.z) / (2 * PI) + 0.5, asin(clamp(d.y, -1, 1)) / PI + 0.5);
                float3 neb = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0).rgb * _Tint.rgb * _Exposure;

                float3 st = stars(d, 180, _StarDensity, 0.06) * 0.6
                          + stars(d, 90, _StarDensity * 0.6, 0.05) * 1.0
                          + stars(d, 40, _StarDensity * 0.25, 0.04) * 2.2;
                return half4(neb + st * _StarBrightness, 1);
            }
            ENDHLSL
        }
    }
}
