#ifndef LAB6_HD
#define LAB6_HD

// Shared HDRP include for the game's hand-written shaders (Glow, planets, particles, fog...).
// HDRP renders camera-relative: TransformObjectToWorld returns positions relative to the camera, which is
// all these shaders need (view directions, distances). Colours are multiplied by the current exposure,
// like every HDRP unlit material (the game uses a fixed exposure where this is 1).

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

// set by Lab6Render (C#): the level's distance haze, the ambient light and the star
float4 _Lab6FogColor;      // rgb = haze colour, a = exp2 density (URP-style: exp(-(density * depth)^2))
float4 _Lab6Ambient;       // rgb = average ambient light (lit particles)

// the haze transmittance URP used (exponential squared)
float Lab6FogKeep(float eyeDepth)
{
    float d = _Lab6FogColor.a * eyeDepth;
    return exp(-d * d);
}

float3 Lab6ApplyFog(float3 c, float eyeDepth)
{
    return lerp(_Lab6FogColor.rgb, c, Lab6FogKeep(eyeDepth));
}

// eye depth of a camera-relative world position
float Lab6EyeDepth(float3 positionRWS)
{
    return -TransformWorldToView(positionRWS).z;
}

#endif
