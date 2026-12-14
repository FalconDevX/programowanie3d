// Particles for HDRP (HDRP has no particle shaders of its own): replaces URP "Particles/Unlit" and
// "Particles/Simple Lit". Property and keyword names match the URP ones, so the game code that sets
// _BaseMap / _BaseColor / _SOFTPARTICLES_ON / _SoftParticleFadeParams / _FADING_ON / _CameraFadeParams keeps working.
//   _Lit = 1   lit by the level's star (wrapped diffuse) + ambient - smoke, dust, mist
//   soft particles: fade where the particle meets solid geometry (no hard lines through rocks)
//   camera fading: fade out close to the camera (no flat card in your face)
//   the level's distance haze is applied like on any lit surface
Shader "Lab6/Particle"
{
    Properties
    {
        _BaseMap ("Texture", 2D) = "white" {}
        [HDR] _BaseColor ("Colour", Color) = (1, 1, 1, 1)
        [Toggle] _Lit ("Lit by the star", Float) = 0
        _SrcBlend ("Src blend", Float) = 5      // SrcAlpha
        _DstBlend ("Dst blend", Float) = 10     // OneMinusSrcAlpha
        _ZWrite ("ZWrite", Float) = 0
        _Cull ("Cull", Float) = 0
        _SoftParticleFadeParams ("Soft fade (near, 1/range)", Vector) = (0, 1, 0, 0)
        _CameraFadeParams ("Camera fade (near, 1/range)", Vector) = (1, 0.5, 0, 0)
        _FogAmount ("Distance haze", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "RenderPipeline" = "HDRenderPipeline" }
        Blend [_SrcBlend] [_DstBlend]
        ZWrite [_ZWrite]
        Cull [_Cull]

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _SOFTPARTICLES_ON
            #pragma multi_compile_local _ _FADING_ON
            #include "Lab6HD.hlsl"

            float4 _Lab6SunDir;     // towards the star
            float4 _Lab6SunColor;   // colour * intensity of the star (as on a lit surface)

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _SoftParticleFadeParams;
                float4 _CameraFadeParams;
                float _Lit, _FogAmount, _SrcBlend, _DstBlend;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; float3 n : TEXCOORD1; float3 rws : TEXCOORD2; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(i);
                float3 ws = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(ws);
                o.color = i.color;
                o.uv = i.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
                o.n = TransformObjectToWorldNormal(i.normalOS);
                o.rws = ws;
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float4 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor * i.color;
                float eye = Lab6EyeDepth(i.rws);

                if (_Lit > 0.5)
                {
                    float3 n = normalize(i.n);
                    float3 l = normalize(_Lab6SunDir.xyz + 1e-5);
                    float wrap = saturate(dot(n, l) * 0.5 + 0.5);    // a puff is a soft volume, light wraps round it
                    // forward scattering: dust and mist between you and the star light up (a silver lining)
                    float toward = saturate(dot(normalize(i.rws), l));
                    float scatter = 1 + 2.5 * pow(toward, 6) + 0.6 * toward * toward;
                    c.rgb *= _Lab6Ambient.rgb + _Lab6SunColor.rgb * wrap * 0.6 * scatter;
                }

                float fade = 1;
            #if defined(_SOFTPARTICLES_ON)
                float scene = LinearEyeDepth(LoadCameraDepth(uint2(i.positionCS.xy)), _ZBufferParams);
                fade *= saturate(_SoftParticleFadeParams.y * ((scene - _SoftParticleFadeParams.x) - eye));
            #endif
            #if defined(_FADING_ON)
                fade *= saturate((eye - _CameraFadeParams.x) * _CameraFadeParams.y);
            #endif

                // haze: alpha-blended particles take the haze colour, additive ones just fade into it
                float keep = lerp(1, Lab6FogKeep(eye), _FogAmount);
                bool additive = _DstBlend < 1.5;     // destination One
                if (additive)
                {
                    c.rgb *= keep;
                    if (_SrcBlend < 1.5) c.rgb *= c.a * fade;   // source One: the blend ignores alpha
                }
                else c.rgb = lerp(_Lab6FogColor.rgb, c.rgb, keep);
                c.a *= fade;
                c.rgb *= GetCurrentExposureMultiplier();
                return c;
            }
            ENDHLSL
        }
    }
}
