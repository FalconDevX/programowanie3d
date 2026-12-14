// Blue hologram for the pilot's transmission (rendered by its own camera into a render texture):
// brightness from the texture's luminance, glowing fresnel rim, moving scanlines, flicker and glitch bands.
// Alpha = brightness, so the render texture composites over the HUD like light.
Shader "Lab6/Hologram"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Colour", Color) = (0.3, 0.7, 1.3, 1)
        _Rim ("Rim power", Float) = 2.2
        _Lines ("Scanline density", Float) = 1300
        _Flicker ("Flicker", Range(0, 1)) = 1
        _Glitch ("Glitch", Range(0, 1)) = 0
        _Band ("Glitch band (y, half height, x shift, strength)", Vector) = (0, 0, 0, 0)
        _Band2 ("Second glitch band", Vector) = (0, 0, 0, 0)
        _Reveal ("Reveal height (object y, from the bottom)", Float) = 10
        _Edge ("Reveal edge width", Float) = 0.03
        _BottomFade ("Bottom fade height (object units)", Float) = 0.2
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "HDRenderPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            ZWrite On
            Cull Back
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "../../Shaders/Lab6HD.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _Color;
                float _Rim, _Lines, _Flicker, _Glitch;
                float4 _Band, _Band2;
                float _Reveal, _Edge, _BottomFade;
            CBUFFER_END

            struct A { float4 pos : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 n : TEXCOORD1; float3 w : TEXCOORD2; float oy : TEXCOORD3; };

            float hash(float x) { return frac(sin(x * 91.17) * 43758.55); }

            V vert(A a)
            {
                V o;
                float3 p = a.pos.xyz;
                // glitch: thin horizontal slices jump sideways for a moment
                float band = floor(p.y * 60 + floor(_Time.y * 14) * 7.3);
                float jump = step(0.93, hash(band)) * (hash(band + 3.1) - 0.5) * 0.02 * _Glitch;
                p.x += jump;
                // signal break-up: whole horizontal slices of the figure shift sideways for a moment
                float inA = step(abs(p.y - _Band.x), _Band.y) * _Band.w;
                float inB = step(abs(p.y - _Band2.x), _Band2.y) * _Band2.w;
                p.x += inA * _Band.z + inB * _Band2.z;
                o.w = TransformObjectToWorld(p);
                o.pos = TransformWorldToHClip(o.w);
                o.n = TransformObjectToWorldNormal(a.n);
                o.uv = a.uv;
                o.oy = a.pos.y;
                return o;
            }

            float4 frag(V i) : SV_Target
            {
                float3 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb;
                float lum = dot(tex, float3(0.3, 0.59, 0.11));
                float3 n = normalize(i.n);
                float3 v = normalize(GetWorldSpaceViewDir(i.w));
                float ndv = saturate(dot(n, v));
                float fres = pow(1 - ndv, _Rim);
                // faces lit by a soft key from the upper front, so the shape reads even where the texture is dark
                float key = saturate(dot(n, normalize(v + float3(0, 0.6, 0)))) * 0.35;
                float base = pow(saturate(lum * 1.8), 0.75) * 0.9 + key + 0.1;
                float lines = 0.72 + 0.28 * sin(i.oy * _Lines - _Time.y * 9);
                float sweep = smoothstep(0.0, 0.02, frac(i.oy * 2.2 - _Time.y * 0.35)) * 0.25 + 0.85;
                float flick = lerp(1, 0.86 + 0.14 * sin(_Time.y * 63) * sin(_Time.y * 17.3), _Flicker);
                float b = (base * lines * sweep + fres * 1.4) * flick;
                float3 c = _Color.rgb * b;

                // inside a glitch band: torn bright / dark lines
                float inA = step(abs(i.oy - _Band.x), _Band.y) * _Band.w;
                float inB = step(abs(i.oy - _Band2.x), _Band2.y) * _Band2.w;
                float g = max(inA, inB);
                float tear = hash(floor(i.oy * 900) + floor(_Time.y * 40));
                b *= lerp(1, tear > 0.5 ? 2.2 : 0.15, g);
                c = _Color.rgb * b + float3(0.3, 0.6, 1.0) * g * step(0.85, tear) * 0.8;
                // materialises from the bottom up (and dissolves top-down): a soft bright scan line at the edge
                float d = _Reveal - i.oy;
                float vis = smoothstep(0, _Edge, d);
                float edge = exp(-d * d / (_Edge * _Edge * 0.08)) * step(-_Edge, d);
                c = c * vis + _Color.rgb * edge * 2.5;
                b = b * vis + edge * 2;
                // the cut-off bottom of the figure melts smoothly into the light rays
                float bottom = smoothstep(0, _BottomFade, i.oy);
                bottom *= bottom;
                c *= bottom;
                b *= bottom;
                float a = saturate(b * 0.9);
                return float4(c, a);
            }
            ENDHLSL
        }
    }
}
