using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Rendering.HighDefinition;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

// URP -> HDRP switch of the project (Lab6 > HDRP > Migrate Project, or batch:
//   Unity -batchmode -projectPath lab6 -executeMethod HdrpMigration.Batch        (switch + convert)
//   Unity -batchmode -projectPath lab6 -executeMethod HdrpMigration.BatchBuild   (+ Windows build)
// What it does (safe to run again - every step skips what is already converted):
//   1. the HDRP asset (Settings/HDRP/Lab6_HDRP.asset) becomes the pipeline of the project and of every quality level
//   2. materials: URP Lit -> HDRP Lit (base / normal / mask / detail / emission maps carried over, the URP detail
//      albedo + detail normal pair packed into an HDRP detail map), URP Unlit -> HDRP Unlit,
//      URP particles -> Lab6/Particle
//   3. lights in prefabs and scenes: URP intensity -> HDRP lux / candela (x pi, see Lab6Render.LightScale)
//   4. cameras in scenes get their HDRP data (clear mode from the camera)
//   5. glTF models are re-imported so their materials are made for HDRP
// The runtime side (sky, haze, light shafts, post-processing) is Scripts/Render/Lab6Render.cs.
public static class HdrpMigration
{
    const string AssetPath = "Assets/Settings/HDRP/Lab6_HDRP.asset";
    const string GenDir = "Assets/Materials/HDRP";

    [MenuItem("Lab6/HDRP/Migrate Project")]
    public static void Migrate()
    {
        SetupPipeline();
        ConvertProject();
        AssetDatabase.SaveAssets();
        Debug.Log("[HDRP] migration done");
    }

    public static void Batch()
    {
        try { Migrate(); EditorApplication.Exit(0); }
        catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }

    public static void BatchBuild()
    {
        try
        {
            Migrate();
            ModelBuilder.Laser();
            MistTexture();
            XWingMaterials();
            NebulaSky();
            CockpitMaterials();
            DestroyerMaterial();
            AssetDatabase.SaveAssets();
            bool ok = ProjectBuilder.BuildWindows();
            EditorApplication.Exit(ok ? 0 : 1);
        }
        catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }

    // ------------------------------------------------------------------ 1. pipeline

    static void SetupPipeline()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
        var asset = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(AssetPath);
        if (asset == null)
        {
            asset = ScriptableObject.CreateInstance<HDRenderPipelineAsset>();
            AssetDatabase.CreateAsset(asset, AssetPath);
        }

        var so = new SerializedObject(asset);
        void Set(string path, System.Action<SerializedProperty> set)
        {
            var p = so.FindProperty("m_RenderPipelineSettings." + path);
            if (p == null) { Debug.LogWarning("[HDRP] no setting " + path); return; }
            set(p);
        }
        // RGBA16: HDR with alpha (the hologram's render texture keeps its transparent background)
        Set("colorBufferFormat", p => p.intValue = (int)UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_SFloat);
        Set("supportCustomPass", p => p.boolValue = true);
        Set("supportSSAO", p => p.boolValue = true);
        Set("supportVolumetrics", p => p.boolValue = false);       // empty space - no participating media
        Set("supportSSR", p => p.boolValue = false);
        Set("supportMotionVectors", p => p.boolValue = true);
        Set("supportDecals", p => p.boolValue = false);
        Set("hdShadowInitParams.maxDirectionalShadowMapResolution", p => p.intValue = 4096);
        Set("hdShadowInitParams.directionalShadowsDepthBits", p => p.intValue = 32);
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(asset);

        GraphicsSettings.defaultRenderPipeline = asset;
        var qs = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
        var levels = qs.FindProperty("m_QualitySettings");
        for (int i = 0; i < levels.arraySize; i++)
            levels.GetArrayElementAtIndex(i).FindPropertyRelative("customRenderPipeline").objectReferenceValue = asset;
        qs.ApplyModifiedPropertiesWithoutUndo();

        // shaders only found by name at runtime (Lab6Render's custom passes)
        AlwaysInclude("Hidden/Lab6/Fog", "Lab6/GodRays", "Lab6/Particle", "Lab6/Glow", "Lab6/SpaceSkybox", "Lab6/Shockwave", "Lab6/StencilMark");
        AssetDatabase.SaveAssets();
    }

    static void AlwaysInclude(params string[] names)
    {
        var gs = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
        var list = gs.FindProperty("m_AlwaysIncludedShaders");
        foreach (var n in names)
        {
            var sh = Shader.Find(n);
            if (sh == null) { Debug.LogWarning("[HDRP] shader not found: " + n); continue; }
            bool has = false;
            for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == sh) has = true;
            if (has) continue;
            list.InsertArrayElementAtIndex(list.arraySize);
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = sh;
        }
        gs.ApplyModifiedPropertiesWithoutUndo();
    }

    // ------------------------------------------------------------------ 2-5

    // called again by ProjectBuilder.BuildScenes (the scene generator still writes URP materials and lights)
    public static void ConvertProject()
    {
        if (!(GraphicsSettings.defaultRenderPipeline is HDRenderPipelineAsset)) return;
        Directory.CreateDirectory(GenDir);
        int mats = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".mat")) continue;
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null && ConvertMaterial(m)) { EditorUtility.SetDirty(m); mats++; }
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[HDRP] materials converted: {mats}");

        int lights = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (path.EndsWith(".glb") || path.EndsWith(".gltf")) continue;
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (root == null || root.GetComponentsInChildren<Light>(true).Length == 0) continue;
            var c = PrefabUtility.LoadPrefabContents(path);
            int n = ConvertLights(c);
            if (n > 0) { PrefabUtility.SaveAsPrefabAsset(c, path); lights += n; }
            PrefabUtility.UnloadPrefabContents(c);
        }

        string active = EditorSceneManager.GetActiveScene().path;
        foreach (var s in EditorBuildSettings.scenes)
        {
            if (!File.Exists(s.path)) continue;
            var scene = EditorSceneManager.OpenScene(s.path, OpenSceneMode.Single);
            int n = 0;
            foreach (var go in scene.GetRootGameObjects())
            {
                n += ConvertLights(go);
                n += ConvertCameras(go);
            }
            if (n > 0) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); lights += n; }
        }
        if (!string.IsNullOrEmpty(active) && File.Exists(active)) EditorSceneManager.OpenScene(active);
        Debug.Log($"[HDRP] lights / cameras converted: {lights}");

        foreach (var guid in AssetDatabase.FindAssets("", new[] { "Assets" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".glb") && !path.EndsWith(".gltf")) continue;
            var imp = AssetImporter.GetAtPath(path);
            if (imp == null || imp.userData == "hdrp") continue;
            imp.userData = "hdrp";
            imp.SaveAndReimport();
        }
        AssetDatabase.SaveAssets();
    }

    // ------------------------------------------------------------------ materials

    static bool ConvertMaterial(Material m)
    {
        if (m.shader == null) return false;
        string s = m.shader.name;
        if (s == "Universal Render Pipeline/Lit" || s == "Universal Render Pipeline/Simple Lit" || s == "Universal Render Pipeline/Complex Lit")
        {
            ToLit(m);
            return true;
        }
        if (s == "Universal Render Pipeline/Unlit")
        {
            ToUnlit(m);
            return true;
        }
        if (s.StartsWith("Universal Render Pipeline/Particles/"))
        {
            ToParticle(m, !s.EndsWith("Unlit"));
            return true;
        }
        return false;
    }

    static Texture Tex(Material m, string n) => m.HasProperty(n) ? m.GetTexture(n) : null;
    static float F(Material m, string n, float def = 0f) => m.HasProperty(n) ? m.GetFloat(n) : def;
    static Color C(Material m, string n, Color def) => m.HasProperty(n) ? m.GetColor(n) : def;
    static Vector4 ST(Material m, string n)
    {
        if (!m.HasProperty(n)) return new Vector4(1, 1, 0, 0);
        var s = m.GetTextureScale(n); var o = m.GetTextureOffset(n);
        return new Vector4(s.x, s.y, o.x, o.y);
    }

    static void ToLit(Material m)
    {
        // URP values first (the shader swap keeps them stored, but read them before anything is overwritten)
        var baseMap = Tex(m, "_BaseMap");
        var baseST = ST(m, "_BaseMap");
        var baseColor = C(m, "_BaseColor", Color.white);
        float metallic = F(m, "_Metallic"), smooth = F(m, "_Smoothness", 0.5f);
        var bump = Tex(m, "_BumpMap");
        float bumpScale = F(m, "_BumpScale", 1f);
        var metalGloss = Tex(m, "_MetallicGlossMap");
        var occ = Tex(m, "_OcclusionMap");
        float occStrength = F(m, "_OcclusionStrength", 1f);
        bool emissive = m.IsKeywordEnabled("_EMISSION");
        var emisMap = Tex(m, "_EmissionMap");
        var emis = C(m, "_EmissionColor", Color.black);
        var detA = Tex(m, "_DetailAlbedoMap");
        var detN = Tex(m, "_DetailNormalMap");
        var detST = ST(m, "_DetailAlbedoMap");
        float detAS = F(m, "_DetailAlbedoMapScale", 1f), detNS = F(m, "_DetailNormalMapScale", 1f);
        bool transparent = F(m, "_Surface") > 0.5f;
        int blend = Mathf.RoundToInt(F(m, "_Blend"));
        float cull = F(m, "_Cull", 2f);
        bool clip = F(m, "_AlphaClip") > 0.5f;
        float cutoff = F(m, "_Cutoff", 0.5f);
        int queue = m.renderQueue;

        m.shader = Shader.Find("HDRP/Lit");
        m.SetTexture("_BaseColorMap", baseMap);
        m.SetTextureScale("_BaseColorMap", new Vector2(baseST.x, baseST.y));
        m.SetTextureOffset("_BaseColorMap", new Vector2(baseST.z, baseST.w));
        m.SetColor("_BaseColor", baseColor);
        m.SetFloat("_Metallic", metallic);
        m.SetFloat("_Smoothness", smooth);
        m.SetTexture("_NormalMap", bump);
        m.SetFloat("_NormalScale", bumpScale);

        Texture mask = (metalGloss != null || occ != null) ? MaskMap(m.name, metalGloss, occ, occStrength) : null;
        m.SetTexture("_MaskMap", mask);
        if (mask != null)
        {
            // R metal, G occlusion, B detail mask, A smoothness (URP: gloss map alpha * _Smoothness)
            m.SetFloat("_MetallicRemapMin", 0f); m.SetFloat("_MetallicRemapMax", metalGloss != null ? 1f : metallic);
            m.SetFloat("_SmoothnessRemapMin", 0f); m.SetFloat("_SmoothnessRemapMax", smooth);
            m.SetFloat("_AORemapMin", 0f); m.SetFloat("_AORemapMax", 1f);
        }

        Texture detail = (detA != null || detN != null) ? DetailMap(detA, detN) : null;
        m.SetTexture("_DetailMap", detail);
        if (detail != null)
        {
            m.SetTextureScale("_DetailMap", new Vector2(detST.x, detST.y));
            m.SetTextureOffset("_DetailMap", new Vector2(detST.z, detST.w));
            m.SetFloat("_LinkDetailsWithBase", 0f);        // URP tiles the detail on the raw UVs
            m.SetFloat("_DetailAlbedoScale", detA != null ? detAS : 0f);
            m.SetFloat("_DetailNormalScale", detN != null ? detNS : 0f);
            m.SetFloat("_DetailSmoothnessScale", 0f);
        }

        m.SetFloat("_UseEmissiveIntensity", 0f);
        m.SetColor("_EmissiveColor", emissive ? emis : Color.black);
        m.SetColor("_EmissiveColorLDR", emissive ? emis : Color.black);
        m.SetTexture("_EmissiveColorMap", emissive ? emisMap : null);

        m.SetFloat("_SurfaceType", transparent ? 1f : 0f);
        // URP blend 0 alpha, 1 premultiply, 2 additive, 3 multiply -> HDRP 0 alpha, 4 premultiply, 1 additive
        m.SetFloat("_BlendMode", blend == 1 ? 4f : blend == 2 ? 1f : 0f);
        m.SetFloat("_DoubleSidedEnable", cull < 0.5f ? 1f : 0f);
        m.SetFloat("_AlphaCutoffEnable", clip ? 1f : 0f);
        m.SetFloat("_AlphaCutoff", cutoff);
        HDShaderUtils.ResetMaterialKeywords(m);
        if (queue >= 2000 && queue != 2000 && queue != 2450 && queue != 3000) m.renderQueue = queue;   // custom offsets
    }

    static void ToUnlit(Material m)
    {
        var baseMap = Tex(m, "_BaseMap");
        var baseST = ST(m, "_BaseMap");
        var baseColor = C(m, "_BaseColor", Color.white);
        bool transparent = F(m, "_Surface") > 0.5f;
        int blend = Mathf.RoundToInt(F(m, "_Blend"));
        float cull = F(m, "_Cull", 2f);
        m.shader = Shader.Find("HDRP/Unlit");
        m.SetTexture("_UnlitColorMap", baseMap);
        m.SetTextureScale("_UnlitColorMap", new Vector2(baseST.x, baseST.y));
        m.SetTextureOffset("_UnlitColorMap", new Vector2(baseST.z, baseST.w));
        m.SetColor("_UnlitColor", baseColor);
        m.SetFloat("_SurfaceType", transparent ? 1f : 0f);
        m.SetFloat("_BlendMode", blend == 1 ? 4f : blend == 2 ? 1f : 0f);
        m.SetFloat("_DoubleSidedEnable", cull < 0.5f ? 1f : 0f);
        HDShaderUtils.ResetMaterialKeywords(m);
    }

    static void ToParticle(Material m, bool lit)
    {
        var baseMap = Tex(m, "_BaseMap");
        var baseST = ST(m, "_BaseMap");
        var baseColor = C(m, "_BaseColor", Color.white);
        bool transparent = F(m, "_Surface", 1f) > 0.5f;
        int blend = Mathf.RoundToInt(F(m, "_Blend"));
        float cull = F(m, "_Cull", 0f);
        bool soft = F(m, "_SoftParticlesEnabled") > 0.5f;
        bool fade = F(m, "_CameraFadingEnabled") > 0.5f;
        var softP = m.HasProperty("_SoftParticleFadeParams") ? m.GetVector("_SoftParticleFadeParams") : new Vector4(0, 1, 0, 0);
        var fadeP = m.HasProperty("_CameraFadeParams") ? m.GetVector("_CameraFadeParams") : new Vector4(1, 0.5f, 0, 0);

        m.shader = Shader.Find("Lab6/Particle");
        m.SetTexture("_BaseMap", baseMap);
        m.SetTextureScale("_BaseMap", new Vector2(baseST.x, baseST.y));
        m.SetTextureOffset("_BaseMap", new Vector2(baseST.z, baseST.w));
        m.SetColor("_BaseColor", baseColor);
        m.SetFloat("_Lit", lit ? 1f : 0f);
        float src = 5f, dst = 10f;     // SrcAlpha, OneMinusSrcAlpha
        if (!transparent) { src = 1f; dst = 0f; }
        else if (blend == 1) { src = 1f; dst = 10f; }     // premultiplied
        else if (blend == 2) { src = 5f; dst = 1f; }      // additive
        else if (blend == 3) { src = 2f; dst = 0f; }      // multiply (DstColor, Zero)
        m.SetFloat("_SrcBlend", src);
        m.SetFloat("_DstBlend", dst);
        m.SetFloat("_ZWrite", transparent ? 0f : 1f);
        m.SetFloat("_Cull", cull);
        m.SetVector("_SoftParticleFadeParams", softP);
        m.SetVector("_CameraFadeParams", fadeP);
        m.shaderKeywords = new string[0];
        if (soft) m.EnableKeyword("_SOFTPARTICLES_ON");
        if (fade) m.EnableKeyword("_FADING_ON");
        m.renderQueue = transparent ? 3000 : 2000;
    }

    // ------------------------------------------------------------------ packed textures

    static Texture2D ReadSource(Texture t)
    {
        if (t == null) return null;
        var path = AssetDatabase.GetAssetPath(t);
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".png" && ext != ".jpg" && ext != ".jpeg") { Debug.LogWarning("[HDRP] cannot read " + path); return null; }
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        tex.LoadImage(File.ReadAllBytes(path));
        return tex;
    }

    static readonly Dictionary<string, Texture2D> made = new Dictionary<string, Texture2D>();

    static Texture2D Save(string name, Texture2D tex)
    {
        string path = $"{GenDir}/{name}.png";
        File.WriteAllBytes(path, tex.EncodeToPNG());
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        ti.textureType = TextureImporterType.Default;
        ti.sRGBTexture = false;          // data, not colour
        ti.mipmapEnabled = true;
        ti.wrapMode = TextureWrapMode.Repeat;
        ti.maxTextureSize = 2048;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
        ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Texture2D MaskMap(string name, Texture metalGloss, Texture occ, float occStrength)
    {
        string key = "mask:" + AssetDatabase.GetAssetPath(metalGloss) + "|" + AssetDatabase.GetAssetPath(occ) + "|" + occStrength;
        if (made.TryGetValue(key, out var done)) return done;
        var mg = ReadSource(metalGloss);
        var oc = ReadSource(occ);
        int w = mg != null ? mg.width : oc != null ? oc.width : 4, h = mg != null ? mg.height : oc != null ? oc.height : 4;
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w, v = (y + 0.5f) / h;
                Color a = mg != null ? mg.GetPixelBilinear(u, v) : new Color(1, 1, 1, 1);
                float ao = oc != null ? Mathf.Lerp(1f, oc.GetPixelBilinear(u, v).g, occStrength) : 1f;
                px[y * w + x] = new Color(a.r, ao, 1f, mg != null ? a.a : 1f);
            }
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
        t.SetPixels(px);
        t.Apply();
        var res = Save(name + "_Mask", t);
        made[key] = res;
        return res;
    }

    // HDRP detail map: R = grey detail albedo (0.5 neutral), G / A = detail normal y / x, B = smoothness (0.5 neutral)
    static Texture2D DetailMap(Texture albedo, Texture normal)
    {
        string key = "detail:" + AssetDatabase.GetAssetPath(albedo) + "|" + AssetDatabase.GetAssetPath(normal);
        if (made.TryGetValue(key, out var done)) return done;
        var al = ReadSource(albedo);
        var nm = ReadSource(normal);
        int w = nm != null ? nm.width : al != null ? al.width : 4, h = nm != null ? nm.height : al != null ? al.height : 4;
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w, v = (y + 0.5f) / h;
                float g = 0.5f;
                if (al != null)
                {
                    // URP's x2 detail is neutral at 0.5 in gamma - the raw file value, HDRP's detail map is neutral at 0.5 too
                    var c = al.GetPixelBilinear(u, v);
                    g = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f;
                }
                var n = nm != null ? nm.GetPixelBilinear(u, v) : new Color(0.5f, 0.5f, 1f, 1f);
                px[y * w + x] = new Color(g, n.g, 0.5f, n.r);
            }
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
        t.SetPixels(px);
        t.Apply();
        string name = "Detail_" + (albedo != null ? albedo.name : "none") + "_" + (normal != null ? normal.name : "none");
        var res = Save(name, t);
        made[key] = res;
        return res;
    }

    // ------------------------------------------------------------------ lights and cameras

    static int ConvertLights(GameObject root)
    {
        int n = 0;
        foreach (var l in root.GetComponentsInChildren<Light>(true))
        {
            if (l.GetComponent<HDAdditionalLightData>() != null) continue;
            float intensity = l.intensity;
            var color = l.color;
            float range = l.range;
            var shadows = l.shadows;
            l.gameObject.AddComponent<HDAdditionalLightData>();
            // the component may reset the light to HDRP defaults - put the (scaled) URP values back
            l.color = color;
            l.range = range;
            l.shadows = shadows;
            l.intensity = intensity * Lab6Render.LightScale;
            EditorUtility.SetDirty(l);
            n++;
        }
        return n;
    }

    static int ConvertCameras(GameObject root)
    {
        int n = 0;
        foreach (var c in root.GetComponentsInChildren<Camera>(true))
        {
            if (c.GetComponent<HDAdditionalCameraData>() != null) continue;
            var hd = c.gameObject.AddComponent<HDAdditionalCameraData>();
            if (c.clearFlags == CameraClearFlags.SolidColor || c.clearFlags == CameraClearFlags.Color)
            {
                hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
                hd.backgroundColorHDR = c.backgroundColor.linear;
            }
            else if (c.clearFlags == CameraClearFlags.Depth || c.clearFlags == CameraClearFlags.Nothing)
                hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.None;
            else
                hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Sky;
            hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            hd.stopNaNs = true;
            hd.dithering = true;
            EditorUtility.SetDirty(hd);
            n++;
        }
        return n;
    }

    // wispy mist sprite: domain-warped fractal noise (streaks and holes, not a round ball) under a soft edge
    [MenuItem("Lab6/HDRP/Make Mist Texture")]
    public static void MistTexture()
    {
        const int n = 512;
        string path = "Assets/Resources/Lab6_MistWisp.png";
        if (System.IO.File.Exists(path)) return;
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
        var px = new Color[n * n];
        float Fbm(float x, float y, int oct)
        {
            float v = 0f, a = 0.5f, f = 1f;
            for (int o = 0; o < oct; o++) { v += a * Mathf.PerlinNoise(x * f + 31.7f * o, y * f + 17.3f * o); a *= 0.5f; f *= 2.03f; }
            return v;
        }
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                float qx = Fbm(u * 3f, v * 3f, 5), qy = Fbm(u * 3f + 5.2f, v * 3f + 1.3f, 5);
                float d = Fbm(u * 3f + 2.2f * qx, v * 3f + 2.2f * qy, 6);
                float du = u - 0.5f, dv = v - 0.5f;
                float r = Mathf.Sqrt(du * du + dv * dv) * 2f;
                float edge = Mathf.SmoothStep(1f, 0.25f, r);
                float a = Mathf.Clamp01((d - 0.28f) * 2.2f) * edge;
                float shade = Mathf.Lerp(0.7f, 1f, d);
                px[y * n + x] = new Color(shade, shade, shade, a * a * (3f - 2f * a));
            }
        t.SetPixels(px);
        System.IO.File.WriteAllBytes(path, t.EncodeToPNG());
        Object.DestroyImmediate(t);
        AssetDatabase.ImportAsset(path);
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        ti.alphaIsTransparency = true;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.mipmapEnabled = true;
        ti.SaveAndReimport();
    }

    // The X-wing's extracted materials came out with a BLACK base colour (only the specular showed - a dark, purplish
    // hull with stripes). Its own painted texture (off-white panels, red stripes, grime) is in _BaseColorMap on UV0.
    [MenuItem("Lab6/HDRP/Fix X-wing Materials")]
    public static void XWingMaterials()
    {
        for (int i = 1; i <= 4; i++)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>($"Assets/Materials/Ship_XWing_00{i}.mat");
            if (m == null) continue;
            m.SetColor("_BaseColor", new Color(0.93f, 0.92f, 0.9f));
            m.SetColor("_Color", new Color(0.93f, 0.92f, 0.9f));
            m.SetFloat("_Metallic", 0.2f);
            m.SetFloat("_Smoothness", 0.38f);
            m.SetFloat("_NormalScale", 1.2f);
            HDShaderUtils.ResetMaterialKeywords(m);
            EditorUtility.SetDirty(m);
        }
        AssetDatabase.SaveAssets();
    }

    // the space sky of every level: an HDR equirectangular panorama of blue nebulae (Art/Space/BlueNebula.hdr);
    // its values are very low (mean ~0.002), hence the high exposure. Every level turns it differently (_Rotation),
    // and a faint procedural nebula in the level's own colours sits on top.
    [MenuItem("Lab6/HDRP/Apply Nebula Sky")]
    public static void NebulaSky()
    {
        const string path = "Assets/Art/Space/BlueNebula.hdr";
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return;
        if (ti.maxTextureSize != 8192 || ti.mipmapEnabled || ti.wrapModeV != TextureWrapMode.Clamp)
        {
            ti.textureShape = TextureImporterShape.Texture2D;
            ti.maxTextureSize = 8192;
            ti.mipmapEnabled = false;
            ti.wrapModeU = TextureWrapMode.Repeat;
            ti.wrapModeV = TextureWrapMode.Clamp;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;   // BC6H
            ti.SaveAndReimport();
        }
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        for (int i = 1; i <= 3; i++)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>($"Assets/Materials/Sky_Nebula{i}.mat");
            if (m == null) continue;
            m.SetTexture("_MainTex", tex);
            m.SetColor("_Tint", Color.white);
            m.SetFloat("_Exposure", 8f);
            m.SetFloat("_StarDensity", 0.1f);
            m.SetFloat("_StarBrightness", 5f);
            m.SetFloat("_NebulaStrength", 0.25f);
            EditorUtility.SetDirty(m);
        }
        AssetDatabase.SaveAssets();
    }

    // Cockpit interior (X-Wing Cockpit Version 2 by MichaelEGA, CC-BY): its glTF materials were flat plastic (metallic 0,
    // no normal maps). HDRP/Lit replacements: the same colour textures + generated normal maps (panel relief from the
    // texture), mask maps (metallic per material, crevice AO, smoothness with grime) and a shared tiling detail map
    // (brushed metal, fine scratches). Textures: Assets/Materials/Cockpit (made from the model's own textures).
    static readonly (string name, float metallic)[] CockpitParts =
    {
        ("detail_black", 0.45f), ("cockpit", 0.6f), ("console", 0.55f), ("console_plate", 0.75f), ("detail_shinymetal", 0.95f),
        ("detail_whiteplastic", 0f), ("hull", 0.65f), ("scope", 0.6f), ("base_grey", 0.6f),
    };

    [MenuItem("Lab6/HDRP/Cockpit Materials")]
    public static void CockpitMaterials()
    {
        const string dir = "Assets/Materials/Cockpit";
        if (!AssetDatabase.IsValidFolder(dir)) return;
        Texture2D Tex(string file, bool normal, bool linear)
        {
            string p = $"{dir}/{file}.png";
            var ti = AssetImporter.GetAtPath(p) as TextureImporter;
            if (ti == null) return null;
            var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (ti.textureType != type || ti.sRGBTexture == linear || ti.maxTextureSize != 2048)
            {
                ti.textureType = type;
                ti.sRGBTexture = !linear;
                ti.maxTextureSize = 2048;
                ti.anisoLevel = 8;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(p);
        }
        var detail = Tex("CK_Detail", false, true);
        var mats = new Dictionary<string, Material>();
        foreach (var (name, metallic) in CockpitParts)
        {
            string path = $"{dir}/CK_{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("HDRP/Lit")); AssetDatabase.CreateAsset(m, path); }
            var baseTex = Tex($"CK_{name}_Base", false, false);
            var normal = Tex($"CK_{name}_Normal", true, true);
            var mask = Tex($"CK_{name}_Mask", false, true);
            m.SetTexture("_BaseColorMap", baseTex);
            m.SetColor("_BaseColor", baseTex != null ? Color.white : new Color(0.38f, 0.38f, 0.38f));
            m.SetTexture("_NormalMap", normal);
            m.SetFloat("_NormalScale", 1f);
            m.SetTexture("_MaskMap", mask);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", 0.4f);
            m.SetFloat("_MetallicRemapMin", 0f); m.SetFloat("_MetallicRemapMax", 1f);
            m.SetFloat("_SmoothnessRemapMin", 0f); m.SetFloat("_SmoothnessRemapMax", 1f);
            m.SetFloat("_AORemapMin", 0f); m.SetFloat("_AORemapMax", 1f);
            m.SetTexture("_DetailMap", detail);
            m.SetTextureScale("_DetailMap", new Vector2(6f, 6f));
            m.SetFloat("_DetailAlbedoScale", 0.6f);
            m.SetFloat("_DetailNormalScale", 0.5f);
            m.SetFloat("_DetailSmoothnessScale", 0.8f);
            m.SetFloat("_DoubleSidedEnable", 1f);
            HDShaderUtils.ResetMaterialKeywords(m);
            EditorUtility.SetDirty(m);
            mats[name] = m;
        }
        AssetDatabase.SaveAssets();
        foreach (var prefabPath in new[] { "Assets/Prefabs/Cockpit.prefab", "Assets/Prefabs/PlayerShip.prefab" })
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null) continue;
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            int n = 0;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var sm = r.sharedMaterials;
                bool changed = false;
                for (int k = 0; k < sm.Length; k++)
                    if (sm[k] != null && mats.TryGetValue(sm[k].name, out var nm)) { sm[k] = nm; changed = true; n++; }
                if (changed) r.sharedMaterials = sm;
            }
            if (n > 0) PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            PrefabUtility.UnloadPrefabContents(root);
            Debug.Log($"[Lab6] cockpit materials: {n} slots in {prefabPath}");
        }
    }

    // Star Destroyer hull: armour plating over the whole ship (generated tiling detail map - plates of slightly
    // different tone, recessed seams, small raised blocks) and a less glossy, more metal finish
    [MenuItem("Lab6/HDRP/Destroyer Material")]
    public static void DestroyerMaterial()
    {
        const string texPath = "Assets/Materials/HDRP/SD_Plating.png";
        var ti = AssetImporter.GetAtPath(texPath) as TextureImporter;
        var m = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/StarDestroyer.mat");
        if (ti == null || m == null) return;
        if (ti.sRGBTexture) { ti.sRGBTexture = false; ti.anisoLevel = 8; ti.SaveAndReimport(); }
        m.SetTexture("_DetailMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
        m.SetTextureScale("_DetailMap", new Vector2(14f, 14f));
        m.SetFloat("_DetailAlbedoScale", 1.4f);
        m.SetFloat("_DetailNormalScale", 1.2f);
        m.SetFloat("_DetailSmoothnessScale", 1f);
        m.SetFloat("_MetallicRemapMax", 0.55f);
        m.SetFloat("_SmoothnessRemapMax", 0.55f);
        HDShaderUtils.ResetMaterialKeywords(m);
        EditorUtility.SetDirty(m);
        AssetDatabase.SaveAssets();
    }
}
