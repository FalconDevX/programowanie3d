using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

// HDRP custom sky: draws one of the game's space sky materials (Lab6/SpaceSkybox - nebula panorama + procedural
// stars). HDRP builds the ambient light and the reflections from the "bake" pass, which also carries the level's
// three-colour ambient (what URP's Trilight ambient did), so lit surfaces get the same fill as before.
// Set up at runtime by Lab6Render (SetSky / SetAmbient).
[Serializable, VolumeComponentMenu("Sky/Lab6 Space Sky")]
[SupportedOnRenderPipeline(typeof(HDRenderPipelineAsset))]
[SkyUniqueID(UniqueId)]
public class SpaceSky : SkySettings
{
    public const int UniqueId = 61001;

    public MaterialParameter material = new MaterialParameter(null);
    public ColorParameter ambientSky = new ColorParameter(new Color(0.12f, 0.14f, 0.22f), true, false, true);
    public ColorParameter ambientEquator = new ColorParameter(new Color(0.07f, 0.07f, 0.11f), true, false, true);
    public ColorParameter ambientGround = new ColorParameter(new Color(0.03f, 0.03f, 0.05f), true, false, true);
    // bumped when the material's own properties change (rotation...), so HDRP rebuilds the lighting
    public IntParameter version = new IntParameter(0);

    public override Type GetSkyRendererType() => typeof(SpaceSkyRenderer);

    public override int GetHashCode()
    {
        int hash = base.GetHashCode();
        unchecked
        {
            hash = hash * 23 + (material.value != null ? material.value.GetEntityId().GetHashCode() : 0);
            hash = hash * 23 + ambientSky.value.GetHashCode();
            hash = hash * 23 + ambientEquator.value.GetHashCode();
            hash = hash * 23 + ambientGround.value.GetHashCode();
            hash = hash * 23 + version.value;
        }
        return hash;
    }
}

class SpaceSkyRenderer : SkyRenderer
{
    readonly MaterialPropertyBlock mpb = new MaterialPropertyBlock();
    static readonly int PixelCoordToViewDir = Shader.PropertyToID("_PixelCoordToViewDirWS");
    static readonly int AmbientSky = Shader.PropertyToID("_AmbientSky");
    static readonly int AmbientEquator = Shader.PropertyToID("_AmbientEquator");
    static readonly int AmbientGround = Shader.PropertyToID("_AmbientGround");
    static readonly int SkyIntensity = Shader.PropertyToID("_SkyIntensity");

    public SpaceSkyRenderer() { SupportDynamicSunLight = false; }

    public override void Build() { }
    public override void Cleanup() { }

    public override void RenderSky(BuiltinSkyParameters builtinParams, bool renderForCubemap, bool renderSunDisk)
    {
        var sky = builtinParams.skySettings as SpaceSky;
        var mat = sky != null ? sky.material.value : null;
        if (mat == null) return;
        int pass = mat.FindPass(renderForCubemap ? "SpaceSkyBake" : "SpaceSkyRender");
        if (pass < 0) return;

        mpb.SetMatrix(PixelCoordToViewDir, builtinParams.pixelCoordToViewDirMatrix);
        mpb.SetColor(AmbientSky, sky.ambientSky.value);
        mpb.SetColor(AmbientEquator, sky.ambientEquator.value);
        mpb.SetColor(AmbientGround, sky.ambientGround.value);
        mpb.SetFloat(SkyIntensity, GetSkyIntensity(sky, builtinParams.debugSettings));
        CoreUtils.DrawFullScreen(builtinParams.commandBuffer, mat, mpb, pass);
    }
}
