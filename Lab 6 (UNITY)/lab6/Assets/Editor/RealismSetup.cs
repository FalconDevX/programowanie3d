using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Realistic look: real sky / planet maps and high-resolution rock detail on the asteroids.
// Textures in Assets/Art/Space/Real (see CREDITS.md):
//   Solar System Scope textures (CC BY 4.0) - Milky Way, Earth, Saturn, Mars, Neptune, Moon
//   Poly Haven "Rock Boulder Dry" (CC0) - asteroid surface detail
//   Unity Labs VFX flipbooks (CC0) - Assets/Art/FX explosion / smoke sequences
// Editor menu: Lab6 > Apply Realistic Look   /   Batch: -executeMethod RealismSetup.Run
[InitializeOnLoad]
public static class RealismSetup
{
    const string Dir = "Assets/Art/Space/Real";
    const string Flag = "Temp/lab6_apply_realism.flag";   // one-shot request (written by tooling): apply, then build

    static RealismSetup()
    {
        if (!File.Exists(Flag)) return;
        EditorApplication.delayCall += () =>
        {
            if (!File.Exists(Flag) || EditorApplication.isPlayingOrWillChangePlaymode) return;
            string target = File.ReadAllText(Flag).Trim();
            File.Delete(Flag);
            Apply();
            if (target.Length > 0)
            {
                var scenes = System.Array.ConvertAll(EditorBuildSettings.scenes, s => s.path);
                var report = BuildPipeline.BuildPlayer(scenes, target, BuildTarget.StandaloneWindows64, BuildOptions.None);
                Debug.Log($"[Lab6] Build: {report.summary.result}");
            }
        };
    }

    [MenuItem("Lab6/Apply Realistic Look")]
    public static void Apply()
    {
        Sky();
        Planets();
        Asteroids();
        Dust();
        Flipbooks();
        OpaqueShips();
        PostProcessing();
        AssetDatabase.SaveAssets();
        Debug.Log("[Lab6] Realistic look applied.");
    }

    public static void Run()
    {
        Apply();
        EditorApplication.Exit(0);
    }

    // ------------------------------------------------------------------ textures

    static Texture2D Tex(string file, int maxSize, bool normal = false, bool alphaFromGray = false, bool clampU = false, bool clampV = true)
    {
        string path = $"{Dir}/{file}";
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) { Debug.LogWarning("[Lab6] missing texture " + path); return null; }
        ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        ti.maxTextureSize = maxSize;
        ti.mipmapEnabled = true;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
        ti.wrapModeU = clampU ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
        ti.wrapModeV = clampV ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
        ti.anisoLevel = 8;
        if (alphaFromGray)
        {
            ti.alphaSource = TextureImporterAlphaSource.FromGrayScale;
            ti.alphaIsTransparency = true;
        }
        ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material Mat(string name) => AssetDatabase.LoadAssetAtPath<Material>($"Assets/Materials/{name}.mat");

    static void SetBase(Material m, Texture2D t)
    {
        if (m == null || t == null) return;
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", t);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", t);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
        EditorUtility.SetDirty(m);
    }

    // ------------------------------------------------------------------ sky

    static void Sky()
    {
        var milkyWay = Tex("MilkyWay.jpg", 8192);
        if (milkyWay == null) return;
        Color[] tints = { new Color(1f, 1f, 1f), new Color(0.92f, 0.97f, 1.05f), new Color(1.05f, 0.97f, 0.92f) };
        for (int i = 1; i <= 3; i++)
        {
            var m = Mat("Sky_Nebula" + i);
            if (m == null) continue;
            m.SetTexture("_MainTex", milkyWay);
            m.SetColor("_Tint", tints[i - 1]);
            m.SetFloat("_Exposure", 1.1f);
            m.SetFloat("_StarDensity", 0.08f);     // the photo already has real stars - only a few extra sparkles
            m.SetFloat("_StarBrightness", 4f);
            EditorUtility.SetDirty(m);
        }
    }

    // ------------------------------------------------------------------ planets

    static void Planet(string name, string file, bool keepEmission = false)
    {
        var m = Mat("Planet_" + name);
        var t = Tex(file, 8192);
        if (m == null || t == null) return;
        SetBase(m, t);
        m.SetTexture("_BumpMap", null);
        m.DisableKeyword("_NORMALMAP");
        if (!keepEmission)
        {
            m.SetTexture("_EmissionMap", null);
            m.SetColor("_EmissionColor", Color.black);
            m.DisableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        }
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", name == "Forest" ? 0.25f : 0.05f);
        EditorUtility.SetDirty(m);
    }

    static void Planets()
    {
        Planet("Forest", "Earth_Day.jpg");
        Planet("GasGiant", "Saturn.jpg");
        Planet("Desert", "Mars.jpg");
        Planet("Ice", "Neptune.jpg");
        Planet("City", "Moon.jpg");
        if (File.Exists($"{Dir}/Venus.jpg")) Planet("Lava", "Venus.jpg");

        var clouds = Tex("Earth_Clouds.jpg", 8192, alphaFromGray: true);
        SetBase(Mat("Planet_Forest_Clouds"), clouds);
        var ring = Tex("Saturn_Ring.png", 8192, clampU: true);
        SetBase(Mat("Planet_GasRing"), ring);

        // softer, thinner atmospheres
        SetGlow("Planet_Forest_Atmosphere", new Color(0.3f, 0.6f, 1.3f));
        SetGlow("Planet_GasGiant_Atmosphere", new Color(0.7f, 0.6f, 0.4f));
        SetGlow("Planet_Desert_Atmosphere", new Color(0.8f, 0.5f, 0.3f));
        SetGlow("Planet_Ice_Atmosphere", new Color(0.35f, 0.6f, 1.3f));
        SetGlow("Planet_City_Atmosphere", new Color(0f, 0f, 0f));      // the Moon has no atmosphere
    }

    static void SetGlow(string mat, Color c)
    {
        var m = Mat(mat);
        if (m == null) return;
        m.SetColor("_Color", c);
        EditorUtility.SetDirty(m);
    }

    // ------------------------------------------------------------------ asteroids

    static void Asteroids()
    {
        // detail albedo for URP Lit "multiply x2": grey-normalised luminance of the rock photo (0.5 = no change)
        string detailPath = $"{Dir}/Rock_DetailX2.png";
        var src = new Texture2D(2, 2);
        src.LoadImage(File.ReadAllBytes($"{Dir}/Rock_Diff.jpg"));
        var px = src.GetPixels();
        double sum = 0;
        foreach (var c in px) sum += c.grayscale;
        float mean = (float)(sum / px.Length);
        for (int i = 0; i < px.Length; i++)
        {
            float g = Mathf.Clamp01(0.5f * px[i].grayscale / mean);
            px[i] = new Color(g, g, g, 1f);
        }
        src.SetPixels(px);
        File.WriteAllBytes(detailPath, src.EncodeToPNG());
        Object.DestroyImmediate(src);
        AssetDatabase.ImportAsset(detailPath);
        var detail = Tex("Rock_DetailX2.png", 2048, clampV: false);
        var detailN = Tex("Rock_Normal.jpg", 2048, normal: true, clampV: false);

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Asteroid1.prefab");
        var original = prefab.GetComponentInChildren<MeshRenderer>().sharedMaterial;
        string matPath = "Assets/Materials/Asteroid_Real.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(m, matPath);
        }
        // copy the asteroid pack's own colour / normal atlas (glTF material property names vary)
        if (original != null && original != m)
        {
            foreach (var prop in original.GetTexturePropertyNames())
            {
                var t = original.GetTexture(prop);
                if (t == null) continue;
                string p = prop.ToLowerInvariant();
                string target = p.Contains("basecolor") || p == "_basemap" || p == "_maintex" ? "_BaseMap"
                              : p.Contains("normal") || p.Contains("bump") ? "_BumpMap"
                              : p.Contains("occlusion") ? "_OcclusionMap" : null;
                if (target == null) continue;
                m.SetTexture(target, t);
                m.SetTextureScale(target, original.GetTextureScale(prop));
                m.SetTextureOffset(target, original.GetTextureOffset(prop));
            }
        }
        m.SetColor("_BaseColor", new Color(0.82f, 0.8f, 0.78f));
        if (m.GetTexture("_BumpMap") != null) { m.EnableKeyword("_NORMALMAP"); m.SetFloat("_BumpScale", 1.2f); }
        m.SetFloat("_Smoothness", 0.12f);
        m.SetFloat("_Metallic", 0f);
        m.SetTexture("_DetailAlbedoMap", detail);
        m.SetTexture("_DetailNormalMap", detailN);
        m.SetTextureScale("_DetailAlbedoMap", new Vector2(10f, 10f));
        m.SetFloat("_DetailAlbedoMapScale", 1f);
        m.SetFloat("_DetailNormalMapScale", 1.1f);
        m.EnableKeyword("_DETAIL_MULX2");
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);

        foreach (var guid in AssetDatabase.FindAssets("Asteroid t:Prefab", new[] { "Assets/Prefabs" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var root = PrefabUtility.LoadPrefabContents(path);
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = m;
                r.sharedMaterials = mats;
            }
            PrefabUtility.SaveAsPrefabAsset(root, path);
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ------------------------------------------------------------------ rock dust (explosions)

    static void Dust()
    {
        Directory.CreateDirectory("Assets/Resources");
        // soft, lumpy puff: radial falloff modulated by a few octaves of value noise
        const int n = 256;
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n - 0.5f, v = (y + 0.5f) / n - 0.5f;
                float r = Mathf.Sqrt(u * u + v * v) * 2f;
                float noise = 0f, amp = 0.5f, f = 4f;
                for (int o = 0; o < 4; o++) { noise += amp * Mathf.PerlinNoise(x / (float)n * f + 13.7f * o, y / (float)n * f + 7.1f * o); amp *= 0.5f; f *= 2f; }
                float a = Mathf.Clamp01(1f - r) * Mathf.Clamp01(1f - r);
                a *= Mathf.Lerp(0.35f, 1.25f, noise);
                float shade = Mathf.Lerp(0.75f, 1f, noise);
                px[y * n + x] = new Color(shade, shade, shade, Mathf.Clamp01(a));
            }
        t.SetPixels(px);
        string texPath = "Assets/Resources/Lab6_DustPuff.png";
        File.WriteAllBytes(texPath, t.EncodeToPNG());
        Object.DestroyImmediate(t);
        AssetDatabase.ImportAsset(texPath);
        var ti = (TextureImporter)AssetImporter.GetAtPath(texPath);
        ti.alphaIsTransparency = true;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.SaveAndReimport();
        var puff = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);

        string matPath = "Assets/Resources/Lab6_Dust.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        var sh = Shader.Find("Universal Render Pipeline/Particles/Simple Lit");
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, matPath); }
        else m.shader = sh;
        m.SetTexture("_BaseMap", puff);
        m.SetColor("_BaseColor", Color.white);
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.SetFloat("_Smoothness", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)RenderQueue.Transparent;
        EditorUtility.SetDirty(m);
    }

    // ------------------------------------------------------------------ explosion flipbooks
    // Unity Labs "Free VFX image sequences & flipbooks" (CC0): Explosion02HD (fireball -> smoke) and
    // Explosion01-nofire (smoke only), 5x5 frames each, RGB + alpha mask.

    static void Flipbooks()
    {
        var fire = FlipTex("Assets/Art/FX/Explosion02HD_5x5.tga");
        var smoke = FlipTex("Assets/Art/FX/Explosion01-nofire_5x5.tga");
        // fireball: unlit (it is the light source), brightened above 1 so the hot frames bloom
        FlipMat("Assets/Resources/Lab6_ExplosionFlip.mat", "Universal Render Pipeline/Particles/Unlit", fire, new Color(2.4f, 2.1f, 1.8f, 1f));
        // smoke / rock dust: lit by the sun so it has real volume and shading
        FlipMat("Assets/Resources/Lab6_SmokeFlip.mat", "Universal Render Pipeline/Particles/Simple Lit", smoke, Color.white);
    }

    static Texture2D FlipTex(string path)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) { Debug.LogWarning("[Lab6] missing flipbook " + path); return null; }
        ti.textureType = TextureImporterType.Default;
        ti.alphaSource = TextureImporterAlphaSource.FromInput;
        ti.alphaIsTransparency = false;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.mipmapEnabled = true;
        ti.maxTextureSize = 2048;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
        ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static void FlipMat(string path, string shader, Texture2D tex, Color baseColor)
    {
        if (tex == null) return;
        Directory.CreateDirectory("Assets/Resources");
        var sh = Shader.Find(shader);
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        else m.shader = sh;
        m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", baseColor);
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)RenderQueue.Transparent;
        EditorUtility.SetDirty(m);
    }

    // ------------------------------------------------------------------ opaque ship materials
    // The X-wing / TIE glTF files mark their hull materials as alpha BLEND: transparent surfaces don't write
    // depth, so when the model turns, inner parts are drawn over the hull. Replace them with opaque URP Lit
    // copies (same textures) in every prefab and scene.

    static readonly System.Collections.Generic.Dictionary<Material, Material> opaque =
        new System.Collections.Generic.Dictionary<Material, Material>();

    static void OpaqueShips()
    {
        opaque.Clear();
        if (!Application.isBatchMode && !UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var root = PrefabUtility.LoadPrefabContents(path);
            if (FixRenderers(root)) PrefabUtility.SaveAsPrefabAsset(root, path);
            PrefabUtility.UnloadPrefabContents(root);
        }
        foreach (var scene in EditorBuildSettings.scenes)
        {
            var sc = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(scene.path);
            bool changed = false;
            foreach (var go in sc.GetRootGameObjects()) changed |= FixRenderers(go);
            if (changed) UnityEditor.SceneManagement.EditorSceneManager.SaveScene(sc);
        }
    }

    static bool FixRenderers(GameObject root)
    {
        bool changed = false;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
            var mats = r.sharedMaterials;
            bool any = false;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (m == null || !IsImportedTransparent(m)) continue;
                mats[i] = OpaqueCopy(m);
                any = true;
            }
            if (any) { r.sharedMaterials = mats; changed = true; }
        }
        return changed;
    }

    static bool IsImportedTransparent(Material m)
    {
        string path = AssetDatabase.GetAssetPath(m);
        if (!path.EndsWith(".glb") && !path.EndsWith(".gltf")) return false;
        if (path.Contains("Asteroids")) return false;
        return m.renderQueue >= 2900 || m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") || m.shader.name.ToLower().Contains("transparent")
               || (m.HasProperty("_Surface") && m.GetFloat("_Surface") > 0.5f);
    }

    static Material OpaqueCopy(Material src)
    {
        if (opaque.TryGetValue(src, out var done)) return done;
        string file = Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(src));
        string name = "Ship_" + file + "_" + src.name.Replace(".", "").Replace(" ", "_");
        string path = $"Assets/Materials/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
        Color baseColor = Color.white;
        foreach (var prop in src.GetPropertyNames(MaterialPropertyType.Vector))
            if (prop.ToLowerInvariant().Contains("basecolor")) baseColor = src.GetColor(prop);
        baseColor.a = 1f;
        m.SetColor("_BaseColor", baseColor);
        foreach (var prop in src.GetTexturePropertyNames())
        {
            var t = src.GetTexture(prop);
            if (t == null) continue;
            string p = prop.ToLowerInvariant();
            string target = p.Contains("basecolor") || p == "_basemap" || p == "_maintex" ? "_BaseMap"
                          : p.Contains("normal") || p.Contains("bump") ? "_BumpMap"
                          : p.Contains("occlusion") ? "_OcclusionMap"
                          : p.Contains("emissive") || p.Contains("emission") ? "_EmissionMap" : null;
            if (target == null) continue;
            m.SetTexture(target, t);
            m.SetTextureScale(target, src.GetTextureScale(prop));
            m.SetTextureOffset(target, src.GetTextureOffset(prop));
        }
        if (m.GetTexture("_BumpMap") != null) m.EnableKeyword("_NORMALMAP");
        if (m.GetTexture("_EmissionMap") != null)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", Color.white);
        }
        m.SetFloat("_Surface", 0f);
        m.SetFloat("_Cull", 0f);            // the source was double-sided
        m.SetFloat("_Metallic", 0.35f);
        m.SetFloat("_Smoothness", 0.45f);
        m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = -1;
        EditorUtility.SetDirty(m);
        opaque[src] = m;
        return m;
    }

    // ------------------------------------------------------------------ camera look

    static void PostProcessing()
    {
        var p = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Materials/PostProcessing.asset");
        if (p == null) return;
        if (!p.TryGet(out MotionBlur mb)) mb = p.Add<MotionBlur>(true);
        mb.active = true;
        mb.mode.Override(MotionBlurMode.CameraOnly);
        mb.quality.Override(MotionBlurQuality.Medium);
        mb.intensity.Override(0.35f);
        mb.clamp.Override(0.05f);
        if (!p.TryGet(out ChromaticAberration ca)) ca = p.Add<ChromaticAberration>(true);
        ca.active = true;
        ca.intensity.Override(0.12f);
        if (!p.TryGet(out FilmGrain fg)) fg = p.Add<FilmGrain>(true);
        fg.active = true;
        fg.type.Override(FilmGrainLookup.Thin1);
        fg.intensity.Override(0.18f);
        fg.response.Override(0.85f);
        if (p.TryGet(out Bloom b))
        {
            b.intensity.Override(1.2f);
            b.scatter.Override(0.75f);
        }
        foreach (var c in p.components) EditorUtility.SetDirty(c);
        EditorUtility.SetDirty(p);
    }
}
