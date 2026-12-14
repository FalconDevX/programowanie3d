#ifndef LAB6_PLANET_COMMON
#define LAB6_PLANET_COMMON

// set every level by Atmosphere (direction TOWARDS the star, and its colour * intensity)
float4 _PlanetSunDir;
float4 _PlanetSunColor;

float3 PlanetSunDir()
{
    float3 d = _PlanetSunDir.xyz;
    return dot(d, d) > 1e-6 ? normalize(d) : normalize(float3(0.42, 0.36, 1));   // menu / not set yet
}

float3 PlanetSunColor()
{
    return dot(_PlanetSunColor.rgb, _PlanetSunColor.rgb) > 1e-6 ? _PlanetSunColor.rgb : float3(1.6, 1.55, 1.5);
}

#endif
