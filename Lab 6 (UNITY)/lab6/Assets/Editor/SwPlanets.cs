using System.IO;
using UnityEditor;
using UnityEngine;

// Star-Wars-style background planets (textures from Tools/generate_sw_planets.py in Assets/Art/Space/Planets).
// Puts the generated maps on the Planet_* materials (replacing the old real Solar System photos) and adds a
// cloud layer to the ice planet. Menu: Lab6 > Apply Star Wars Planets. Also runs when "lab6_planets.flag"
// exists in the project folder. RealismSetup.Apply() calls it too, so re-applying the realistic look keeps these planets.
[InitializeOnLoad]
public static class SwPlanets
{
    const string Dir = "Assets/Art/Space/Planets";
    const string Flag = "lab6_planets.flag";
    static double next;

    static SwPlanets()
    {
        EditorApplication.update += Poll;
    }

    static void Poll()
    {
        if (EditorApplication.timeSinceStartup < next) return;
        next = EditorApplication.timeSinceStartup + 0.5;
        if (!File.Exists(Flag) || Application.isBatchMode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
        File.Delete(Flag);
        Apply();
    }

    static Texture2D Tex(string file, bool normal = false, bool alpha = false, bool clampU = false)
    {
        string path = $"{Dir}/{file}.png";
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return null;
        ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        ti.alphaIsTransparency = alpha;
        ti.wrapModeU = clampU ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
        ti.wrapModeV = TextureWrapMode.Clamp;
        ti.maxTextureSize = clampU ? 1024 : 4096;
        ti.mipmapEnabled = true;
        ti.anisoLevel = 8;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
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

    static void Surface(string name, float emission, float smoothness)
    {
        var m = Mat("Planet_" + name);
        if (m == null) { Debug.LogWarning("[Lab6] missing material Planet_" + name); return; }
        SetBase(m, Tex(name + "_Albedo"));
        var n = Tex(name + "_Normal", normal: true);
        m.SetTexture("_BumpMap", n);
        m.SetFloat("_BumpScale", 1f);
        if (n != null) m.EnableKeyword("_NORMALMAP"); else m.DisableKeyword("_NORMALMAP");
        var e = Tex(name + "_Emission");
        if (e != null && emission > 0f)
        {
            m.SetTexture("_EmissionMap", e);
            m.SetColor("_EmissionColor", Color.white * emission);
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        else
        {
            m.SetTexture("_EmissionMap", null);
            m.SetColor("_EmissionColor", Color.black);
            m.DisableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        }
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        EditorUtility.SetDirty(m);
    }

    static void Glow(string mat, Color c)
    {
        var m = Mat(mat);
        if (m == null) return;
        m.SetColor("_Color", c);
        EditorUtility.SetDirty(m);
    }

    // cloud layer on a planet prefab (material cloned from the forest clouds), created if missing
    static void Clouds(string name, float spin)
    {
        var tex = Tex(name + "_Clouds", alpha: true);
        if (tex == null) return;
        string matPath = $"Assets/Materials/Planet_{name}_Clouds.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (m == null)
        {
            var src = Mat("Planet_Forest_Clouds");
            if (src == null) return;
            m = new Material(src);
            AssetDatabase.CreateAsset(m, matPath);
        }
        SetBase(m, tex);

        string prefabPath = $"Assets/Prefabs/Planet_{name}.prefab";
        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        if (root == null) return;
        if (root.transform.Find("Clouds") == null)
        {
            var body = root.transform.Find("Body");
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Clouds";
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localEulerAngles = new Vector3(0f, 40f, 12f);
            go.transform.localScale = Vector3.one * (body != null ? body.localScale.x * 1.013f : 912f);
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            var sp = go.AddComponent<Spinner>();
            sp.speed = new Vector3(0f, spin, 0f);
            sp.bob = 0f;
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        PrefabUtility.UnloadPrefabContents(root);
    }

    [MenuItem("Lab6/Apply Star Wars Planets")]
    public static void Apply()
    {
        Surface("Desert", 0f, 0.05f);
        Surface("Ice", 0f, 0.3f);
        Surface("Forest", 0f, 0.15f);
        Surface("Lava", 3f, 0.1f);
        Surface("City", 1.6f, 0.2f);
        Surface("GasGiant", 0f, 0.05f);

        SetBase(Mat("Planet_Forest_Clouds"), Tex("Forest_Clouds", alpha: true));
        Clouds("Ice", 0.8f);
        SetBase(Mat("Planet_GasRing"), Tex("GasRing", alpha: true, clampU: true));

        Glow("Planet_Desert_Atmosphere", new Color(0.9f, 0.65f, 0.4f));
        Glow("Planet_Ice_Atmosphere", new Color(0.5f, 0.75f, 1.3f));
        Glow("Planet_Forest_Atmosphere", new Color(0.3f, 0.6f, 1.3f));
        Glow("Planet_Lava_Atmosphere", new Color(1.4f, 0.4f, 0.12f));
        Glow("Planet_City_Atmosphere", new Color(0.45f, 0.55f, 0.9f));
        Glow("Planet_GasGiant_Atmosphere", new Color(0.9f, 0.7f, 0.5f));

        AssetDatabase.SaveAssets();
        Debug.Log("[Lab6] Star Wars planets applied.");
    }
}
