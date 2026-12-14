using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

// HDRP environment of the whole game: one persistent object holding
//   - a global volume (fixed exposure, the space sky, tonemapping, bloom, colour grading, shadows, AO)
//   - the full-screen custom passes: the level's distance haze (Fog) and the light shafts (GodRays)
// The game code still describes the look the URP way (RenderSettings.fog / fogColor / fogDensity, the Trilight
// ambient colours, RenderSettings.skybox and RenderSettings.sun); this object mirrors those values into HDRP every
// frame, so scenes and scripts didn't need to be rewritten. Light intensities: see Lab6Render.Lux.
public class Lab6Render : MonoBehaviour
{
    // URP lights add colour * intensity; HDRP lights are physical (lux / candela) and the diffuse BRDF divides by pi.
    // With the fixed exposure below (multiplier 1) a URP intensity times pi gives the same brightness.
    public const float LightScale = Mathf.PI;
    public static float Lux(float urpIntensity) => urpIntensity * LightScale;

    public static Lab6Render I { get; private set; }

    // A light made by code. HDRP gives a bare Light its own defaults when it first sees it (a directional light
    // becomes a 100 000 lux sun), so the HDRP data is added right away, with the unit Lux / Candela matches.
    // Set the intensity after this call (in Lux() units).
    public static Light AddLight(GameObject go, LightType type)
    {
        var l = go.AddComponent<Light>();
        l.type = type;
        if (go.GetComponent<HDAdditionalLightData>() == null) go.AddComponent<HDAdditionalLightData>();
        l.lightUnit = type == LightType.Directional ? LightUnit.Lux : LightUnit.Candela;
        l.intensity = 0f;
        return l;
    }

    VolumeProfile profile;
    SpaceSky sky;
    HDShadowSettings shadows;
    FullScreenCustomPass fogPass, raysPass;
    Material skyMat, cubeSky;
    float skyRot = float.NaN;
    bool ultra;

    static readonly int FogColorId = Shader.PropertyToID("_Lab6FogColor");
    static readonly int AmbientId = Shader.PropertyToID("_Lab6Ambient");
    static readonly int SunDirId = Shader.PropertyToID("_Lab6SunDir");
    static readonly int SunColorId = Shader.PropertyToID("_Lab6SunColor");
    static readonly int RotationId = Shader.PropertyToID("_Rotation");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Boot()
    {
        if (!(GraphicsSettings.currentRenderPipeline is HDRenderPipelineAsset)) return;
        var go = new GameObject("Lab6 Render");
        DontDestroyOnLoad(go);
        I = go.AddComponent<Lab6Render>();
        I.Build();
        SceneManager.sceneLoaded += (s, m) => { if (I != null) I.SceneLoaded(); };
    }

    // ------------------------------------------------------------------ setup

    void Build()
    {
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "Lab6 Space";

        // exposure fixed so that 1 unit of colour on screen = 1 (all the hand-written shaders multiply by it)
        var exp = profile.Add<Exposure>(true);
        exp.mode.Override(ExposureMode.Fixed);
        exp.fixedExposure.Override(0f);

        var env = profile.Add<VisualEnvironment>(true);
        env.skyType.Override(SpaceSky.UniqueId);
        env.skyAmbientMode.Override(SkyAmbientMode.Dynamic);
        sky = profile.Add<SpaceSky>(true);
        sky.skyIntensityMode.Override(SkyIntensityMode.Exposure);
        sky.exposure.Override(0f);
        sky.multiplier.Override(1f);
        sky.updateMode.Override(EnvironmentUpdateMode.OnChanged);

        // HDRP's own fog would double the game's haze (Fog custom pass) - off, and no volumetrics in space
        profile.Add<Fog>(true).enabled.Override(false);

        // same grading as the URP profile the game was tuned with (Materials/PostProcessing.asset)
        var tm = profile.Add<Tonemapping>(true);
        tm.mode.Override(TonemappingMode.Neutral);
        var bloom = profile.Add<Bloom>(true);
        bloom.threshold.Override(1.05f);
        bloom.intensity.Override(0.32f);
        bloom.scatter.Override(0.62f);
        bloom.tint.Override(new Color(0.82f, 0.96f, 1f));
        var ca = profile.Add<ColorAdjustments>(true);
        ca.postExposure.Override(0.0f);   // darker overall (was +0.55 EV)
        ca.contrast.Override(4f);
        ca.colorFilter.Override(new Color(0.9f, 0.99f, 1f));
        ca.saturation.Override(-10f);
        var vig = profile.Add<Vignette>(true);
        vig.intensity.Override(0.15f);
        vig.smoothness.Override(0.2f);
        // the previous look had no motion blur / depth of field - keep it sharp
        profile.Add<MotionBlur>(true).intensity.Override(0f);
        profile.Add<DepthOfField>(true).focusMode.Override(DepthOfFieldMode.Off);

        shadows = profile.Add<HDShadowSettings>(true);
        shadows.maxShadowDistance.Override(160f);
        shadows.cascadeShadowSplitCount.Override(3);

        var ao = profile.Add<ScreenSpaceAmbientOcclusion>(true);
        ao.intensity.Override(0.6f);
        ao.radius.Override(1.5f);

        // screen-space contact shadows drew contour bands across the ship's curved hull - off
        profile.Add<ContactShadows>(true).enable.Override(false);

        var vol = gameObject.AddComponent<Volume>();
        vol.isGlobal = true;
        vol.priority = 100f;      // above the old URP volumes left in the scenes (they are ignored by HDRP anyway)
        vol.sharedProfile = profile;

        // custom passes: haze over the solid geometry before the transparent objects, light shafts before post
        var fogShader = Shader.Find("Hidden/Lab6/Fog");
        var rayShader = Shader.Find("Lab6/GodRays");
        var fogVol = gameObject.AddComponent<CustomPassVolume>();
        fogVol.isGlobal = true;
        fogVol.injectionPoint = CustomPassInjectionPoint.BeforeTransparent;
        if (fogShader != null)
        {
            fogPass = (FullScreenCustomPass)fogVol.AddPassOfType<FullScreenCustomPass>();
            fogPass.name = "Lab6 Haze";
            fogPass.fullscreenPassMaterial = new Material(fogShader) { name = "Lab6 Haze" };
            fogPass.materialPassName = "Custom Pass 0";
            fogPass.fetchColorBuffer = false;
            fogPass.targetColorBuffer = CustomPass.TargetBuffer.Camera;
            fogPass.targetDepthBuffer = CustomPass.TargetBuffer.Camera;   // the stencil test (planets stay clear)
            fogPass.clearFlags = ClearFlag.None;
        }
        var rayVol = gameObject.AddComponent<CustomPassVolume>();
        rayVol.isGlobal = true;
        rayVol.injectionPoint = CustomPassInjectionPoint.BeforePostProcess;
        if (rayShader != null)
        {
            raysPass = (FullScreenCustomPass)rayVol.AddPassOfType<FullScreenCustomPass>();
            raysPass.name = "Lab6 Light Shafts";
            raysPass.fullscreenPassMaterial = new Material(rayShader) { name = "Lab6 Light Shafts" };
            raysPass.materialPassName = "Custom Pass 0";
            raysPass.fetchColorBuffer = false;
            raysPass.targetColorBuffer = CustomPass.TargetBuffer.Camera;
            raysPass.targetDepthBuffer = CustomPass.TargetBuffer.None;
            raysPass.clearFlags = ClearFlag.None;
        }
        if (fogShader == null || rayShader == null) Debug.LogWarning("[Lab6Render] haze / light shaft shader missing from the build");

        SceneLoaded();
    }

    void SceneLoaded()
    {
        skyMat = null;
        skyRot = float.NaN;
        Sync();
    }

    // ------------------------------------------------------------------ per frame

    float lodBias = -1f;
    Camera lodCam;

    void LateUpdate()
    {
        Sync();
        // HDRP ignores QualitySettings.lodBias (the game's view-distance setting) unless the camera overrides it
        var cam = Camera.main;
        if (cam != null && (cam != lodCam || QualitySettings.lodBias != lodBias))
        {
            lodCam = cam;
            lodBias = QualitySettings.lodBias;
            ApplyLodBias(cam);
        }
    }

    static void ApplyLodBias(Camera cam)
    {
        var hd = cam.GetComponent<HDAdditionalCameraData>();
        if (hd == null) hd = cam.gameObject.AddComponent<HDAdditionalCameraData>();
        hd.customRenderingSettings = true;
        var mask = hd.renderingPathCustomFrameSettingsOverrideMask;
        var fs = hd.renderingPathCustomFrameSettings;
        mask.mask[(uint)FrameSettingsField.LODBiasMode] = true;
        mask.mask[(uint)FrameSettingsField.LODBias] = true;
        fs.lodBiasMode = LODBiasMode.OverrideQualitySettings;
        fs.lodBias = QualitySettings.lodBias;
        hd.renderingPathCustomFrameSettingsOverrideMask = mask;
        hd.renderingPathCustomFrameSettings = fs;
    }

    void Sync()
    {
        // sky: the scene's / level's skybox material (Lab6/SpaceSkybox); a rotation change rebuilds the lighting
        // HDRP writes its own baked "Skybox/Cubemap" into RenderSettings.skybox once it renders - only the game's own
        // space skies (Lab6/SpaceSkybox) count; anything else keeps the sky chosen last
        var m = RenderSettings.skybox;
        if (m == null || m.shader == null || m.shader.name != "Lab6/SpaceSkybox") m = skyMat;
        float rot = m != null && m.HasProperty(RotationId) ? m.GetFloat(RotationId) : 0f;
        if (m != skyMat || rot != skyRot)
        {
            skyMat = m;
            skyRot = rot;
            sky.material.Override(SkyMaterial(m, rot));
            sky.version.Override(sky.version.value + 1);
        }

        // ambient: URP Trilight colours (gamma colours in the settings, linear on the GPU)
        Color a0 = RenderSettings.ambientSkyColor.linear, a1 = RenderSettings.ambientEquatorColor.linear, a2 = RenderSettings.ambientGroundColor.linear;
        float ai = RenderSettings.ambientIntensity;
        if (RenderSettings.ambientMode != AmbientMode.Trilight) { a0 = a1 = a2 = RenderSettings.ambientLight.linear; }
        a0 *= ai; a1 *= ai; a2 *= ai;
        if (sky.ambientSky.value != a0) sky.ambientSky.Override(a0);
        if (sky.ambientEquator.value != a1) sky.ambientEquator.Override(a1);
        if (sky.ambientGround.value != a2) sky.ambientGround.Override(a2);
        Shader.SetGlobalColor(AmbientId, (a0 + a1 + a2) / 3f);

        // haze: exponential squared, like URP's fog
        Shader.SetGlobalVector(FogColorId, RenderSettings.fog
            ? new Vector4(RenderSettings.fogColor.linear.r, RenderSettings.fogColor.linear.g, RenderSettings.fogColor.linear.b, RenderSettings.fogDensity)
            : Vector4.zero);

        // the star, for the lit particles (URP units, like the colours the particles were tuned with)
        var sun = RenderSettings.sun;
        if (sun != null && sun.isActiveAndEnabled)
        {
            Shader.SetGlobalVector(SunDirId, -sun.transform.forward);
            Shader.SetGlobalColor(SunColorId, sun.color.linear * (sun.intensity / LightScale));
        }
        else
        {
            Shader.SetGlobalVector(SunDirId, new Vector4(0.4f, 0.35f, 1f, 0f).normalized);
            Shader.SetGlobalColor(SunColorId, new Color(1.2f, 1.2f, 1.2f));
        }
    }

    // the material the HDRP sky draws: the game's own space sky as it is, or a Unity "Skybox/Cubemap" (the real
    // Milky Way maps) translated into Lab6/SpaceSkybox's cubemap mode; anything else - the default space sky
    Material SkyMaterial(Material m, float rot)
    {
        if (m != null && m.shader != null && m.shader.name == "Lab6/SpaceSkybox") return m;
        var shader = Shader.Find("Lab6/SpaceSkybox");
        if (shader == null) return null;
        if (cubeSky == null) cubeSky = new Material(shader) { name = "Lab6 Cubemap Sky", hideFlags = HideFlags.DontSave };
        var cube = m != null && m.HasProperty("_Tex") ? m.GetTexture("_Tex") as Cubemap : null;
        if (cube == null)
        {
            // no usable sky: plain procedural stars on black
            cubeSky.SetFloat("_CubeMode", 0f);
            cubeSky.SetTexture("_MainTex", Texture2D.blackTexture);
            cubeSky.SetFloat("_Rotation", rot);
            return cubeSky;
        }
        // built-in skybox: colour = texture * tint * 2 (gamma 'double', 4.59 in linear) * exposure;
        // it rotates the sky mesh, so the texture is looked up with the opposite rotation
        Color tint = m.HasProperty("_Tint") ? m.GetColor("_Tint").linear : new Color(0.214f, 0.214f, 0.214f);
        float exposure = m.HasProperty("_Exposure") ? m.GetFloat("_Exposure") : 1f;
        cubeSky.SetFloat("_CubeMode", 1f);
        cubeSky.SetTexture("_Cube", cube);
        cubeSky.SetColor("_CubeTint", tint * 4.59479f * exposure);
        cubeSky.SetFloat("_Rotation", -rot);
        return cubeSky;
    }

    // ------------------------------------------------------------------ quality

    // ULTRA: longer, sharper sun shadows (was the URP asset's shadow distance / resolution / cascades)
    public static void SetUltra(bool on, Light sun)
    {
        if (I == null) return;
        I.ultra = on;
        I.shadows.maxShadowDistance.Override(on ? 260f : 160f);
        I.shadows.cascadeShadowSplitCount.Override(on ? 4 : 3);
        if (sun != null)
        {
            var hd = sun.GetComponent<HDAdditionalLightData>();
            if (hd == null) hd = sun.gameObject.AddComponent<HDAdditionalLightData>();
            hd.SetShadowResolutionOverride(true);
            hd.SetShadowResolution(on ? 4096 : 2048);
            // no shadow acne (striped self-shadowing) on the smooth, curved hull panels
            hd.normalBias = 1.6f;
            hd.slopeBias = 1.2f;
        }
    }

    // a camera that must not get the haze / light shafts / post-processing (the hologram's render texture)
    public static void PlainCamera(Camera cam)
    {
        var hd = cam.GetComponent<HDAdditionalCameraData>();
        if (hd == null) hd = cam.gameObject.AddComponent<HDAdditionalCameraData>();
        hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
        hd.backgroundColorHDR = new Color(0f, 0f, 0f, 0f);
        hd.customRenderingSettings = true;
        var mask = hd.renderingPathCustomFrameSettingsOverrideMask;
        var fs = hd.renderingPathCustomFrameSettings;
        foreach (var f in new[] { FrameSettingsField.Postprocess, FrameSettingsField.CustomPass, FrameSettingsField.ShadowMaps,
                                  FrameSettingsField.SSAO, FrameSettingsField.ContactShadows, FrameSettingsField.Volumetrics })
        {
            mask.mask[(uint)f] = true;
            fs.SetEnabled(f, false);
        }
        hd.renderingPathCustomFrameSettingsOverrideMask = mask;
        hd.renderingPathCustomFrameSettings = fs;
        hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
    }

    // graphics quality (Settings.Quality 0..3) for a game camera
    public static void ApplyCameraQuality(Camera cam, int q)
    {
        var hd = cam.GetComponent<HDAdditionalCameraData>();
        if (hd == null) hd = cam.gameObject.AddComponent<HDAdditionalCameraData>();
        hd.antialiasing = q >= 2 ? HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing
                        : q == 1 ? HDAdditionalCameraData.AntialiasingMode.FastApproximateAntialiasing
                        : HDAdditionalCameraData.AntialiasingMode.None;
        hd.SMAAQuality = q >= 3 ? HDAdditionalCameraData.SMAAQualityLevel.High : HDAdditionalCameraData.SMAAQualityLevel.Medium;
        hd.stopNaNs = true;
        hd.dithering = true;
        // LOW: no post-processing and no AO (as on URP); every level: the game's LOD distances
        hd.customRenderingSettings = true;
        var mask = hd.renderingPathCustomFrameSettingsOverrideMask;
        var fs = hd.renderingPathCustomFrameSettings;
        foreach (var f in new[] { FrameSettingsField.Postprocess, FrameSettingsField.SSAO, FrameSettingsField.ContactShadows })
        {
            mask.mask[(uint)f] = q == 0;
            fs.SetEnabled(f, q != 0);
        }
        hd.renderingPathCustomFrameSettingsOverrideMask = mask;
        hd.renderingPathCustomFrameSettings = fs;
        ApplyLodBias(cam);
    }
}
