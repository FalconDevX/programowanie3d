// Space sky: nebula from an equirectangular panorama + crisp procedural stars computed in the shader
// (stars stay sharp at any resolution, so the nebula texture can be small).
// HDRP version: drawn by the custom sky SpaceSky (Scripts/Render/SpaceSky.cs) as a full-screen pass.
//   pass 0 "SpaceSkyBake"   - the sky cube HDRP builds the ambient light and the reflections from: nebula +
//                             the level's three-colour ambient (sky / horizon / ground), no stars
//   pass 1 "SpaceSkyRender" - what the camera sees: nebula + stars
Shader "Lab6/SpaceSkybox"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("Nebula (equirect)", 2D) = "black" {}
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Exposure ("Nebula exposure", Range(0, 40)) = 1.4
        _Rotation ("Rotation", Range(0, 360)) = 0
        _StarDensity ("Star density", Range(0, 1)) = 0.35
        _StarBrightness ("Star brightness", Range(0, 20)) = 6
        // procedural nebula clouds over the photo: two colours, dark dust lanes, bright cores
        [HDR] _NebulaA ("Nebula colour A", Color) = (0.55, 0.12, 0.5, 1)
        [HDR] _NebulaB ("Nebula colour B", Color) = (0.1, 0.35, 0.7, 1)
        _NebulaStrength ("Nebula strength", Range(0, 4)) = 1
        _NebulaSeed ("Nebula seed", Float) = 0
        // cubemap mode: a Unity "Skybox/Cubemap" sky (the real Milky Way maps) drawn through this shader
        [NoScaleOffset] _Cube ("Sky cubemap", Cube) = "black" {}
        _CubeMode ("Cubemap mode", Float) = 0
        _CubeTint ("Cubemap colour (linear, x exposure)", Color) = (1, 1, 1, 1)
    }

    HLSLINCLUDE
    #pragma vertex Vert
    #pragma target 4.5
    #pragma editor_sync_compilation

    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Sky/SkyUtils.hlsl"

    TEXTURE2D(_MainTex);
    SAMPLER(sampler_MainTex);
    TEXTURECUBE(_Cube);
    SAMPLER(sampler_Cube);
    float _CubeMode;
    float4 _NebulaA, _NebulaB;
    float _NebulaStrength, _NebulaSeed;
    float4 _CubeTint;
    float4 _Tint;
    float _Exposure, _Rotation, _StarDensity, _StarBrightness;

    // set per draw by SpaceSkyRenderer
    float4 _AmbientSky, _AmbientEquator, _AmbientGround;
    float _SkyIntensity;

    struct Attributes { uint vertexID : SV_VertexID; UNITY_VERTEX_INPUT_INSTANCE_ID };
    struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };

    Varyings Vert(Attributes input)
    {
        Varyings output;
        UNITY_SETUP_INSTANCE_ID(input);
        UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
        output.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID, UNITY_RAW_FAR_CLIP_VALUE);
        return output;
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

    // direction the camera looks at through this pixel, rotated like the old skybox
    float3 SkyDir(Varyings input)
    {
        float3 v = -GetSkyViewDirWS(input.positionCS.xy);
        float a = radians(_Rotation);
        float s = sin(a), c = cos(a);
        return normalize(float3(c * v.x - s * v.z, v.y, s * v.x + c * v.z));
    }

    float vnoise(float3 p)
    {
        float3 i = floor(p), f = frac(p);
        f = f * f * (3 - 2 * f);
        float n000 = hash33(i).x, n100 = hash33(i + float3(1,0,0)).x, n010 = hash33(i + float3(0,1,0)).x, n110 = hash33(i + float3(1,1,0)).x;
        float n001 = hash33(i + float3(0,0,1)).x, n101 = hash33(i + float3(1,0,1)).x, n011 = hash33(i + float3(0,1,1)).x, n111 = hash33(i + float3(1,1,1)).x;
        return lerp(lerp(lerp(n000, n100, f.x), lerp(n010, n110, f.x), f.y), lerp(lerp(n001, n101, f.x), lerp(n011, n111, f.x), f.y), f.z);
    }
    float fbm(float3 p, int oct)
    {
        float v = 0, a = 0.5;
        for (int o = 0; o < oct; o++) { v += a * vnoise(p); p = p * 2.03 + 11.7; a *= 0.5; }
        return v;
    }
    // big soft clouds (domain warped - wisps and filaments), a second colour inside, dark dust lanes
    float3 Clouds(float3 d, int oct)
    {
        if (_NebulaStrength <= 0) return 0;
        float3 p = d * 2.2 + _NebulaSeed;
        float3 q = float3(fbm(p, 4), fbm(p + 5.2, 4), fbm(p + 9.1, 4));
        float n = fbm(p * 1.3 + q * 2.4, oct);
        float band = saturate(1 - abs(d.y * 0.9 + (q.x - 0.5) * 1.2));     // gathered into a broad band across the sky
        float cloud = pow(saturate((n - 0.38) * 2.4), 2.2) * (0.35 + 0.65 * band);
        float inner = pow(saturate((fbm(p * 2.7 + q * 3.0 + 3.3, oct) - 0.45) * 3), 2);
        float lanes = saturate((fbm(p * 3.4 + 7.7, oct) - 0.42) * 3.5);   // dark dust lanes cut through it
        float3 c = _NebulaA.rgb * cloud + _NebulaB.rgb * cloud * inner * 1.6;
        c *= 1 - lanes * 0.75;
        return c * _NebulaStrength;
    }

    float3 Nebula(float3 d)
    {
        if (_CubeMode > 0.5) return SAMPLE_TEXTURECUBE_LOD(_Cube, sampler_Cube, d, 0).rgb * _CubeTint.rgb;
        float2 uv = float2(atan2(d.x, d.z) / (2 * PI) + 0.5, asin(clamp(d.y, -1, 1)) / PI + 0.5);
        return SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0).rgb * _Tint.rgb * _Exposure;
    }

    float4 FragBake(Varyings input) : SV_Target
    {
        float3 d = SkyDir(input);
        float y = -GetSkyViewDirWS(input.positionCS.xy).y;   // unrotated: up is up
        // URP "Trilight" ambient as sky radiance: HDRP turns it into the same diffuse light (albedo * colour)
        float3 amb = y > 0 ? lerp(_AmbientEquator.rgb, _AmbientSky.rgb, y) : lerp(_AmbientEquator.rgb, _AmbientGround.rgb, -y);
        return float4(((Nebula(d) + Clouds(d, 3)) * 0.5 + amb) * _SkyIntensity, 1);
    }

    float4 FragRender(Varyings input) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
        float3 d = SkyDir(input);
        float3 st = stars(d, 180, _StarDensity, 0.06) * 0.6
                  + stars(d, 90, _StarDensity * 0.6, 0.05) * 1.0
                  + stars(d, 40, _StarDensity * 0.25, 0.04) * 2.2;
        float3 neb = Clouds(d, 6);
        // stars are dimmed a little behind the thick parts of the clouds
        float3 c = (Nebula(d) + neb + st * _StarBrightness * (1 - _CubeMode) * (1 - saturate(dot(neb, 1.5)) * 0.5)) * _SkyIntensity;
        return float4(c * GetCurrentExposureMultiplier(), 1);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "PreviewType" = "Skybox" }
        Pass
        {
            Name "SpaceSkyBake"
            ZWrite Off ZTest Always Blend Off Cull Off
            HLSLPROGRAM
            #pragma fragment FragBake
            ENDHLSL
        }
        Pass
        {
            Name "SpaceSkyRender"
            ZWrite Off ZTest LEqual Blend Off Cull Off
            HLSLPROGRAM
            #pragma fragment FragRender
            ENDHLSL
        }
    }
    Fallback Off
}
