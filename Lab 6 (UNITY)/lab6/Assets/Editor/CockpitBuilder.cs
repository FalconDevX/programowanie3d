using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// Builds the first-person cockpit prefab from the imported X-wing cockpit model (Assets/Models/Imported/XWingCockpit.glb)
// and adds glowing extras: soft lamp glows, two holographic instrument displays and an interior light.
// Prefab origin = pilot's eye, looking along +Z with +Y up.
public static class CockpitBuilder
{
    const string ModelPath = "Assets/Models/Imported/XWingCockpit.glb";
    const string MatDir = "Assets/Materials";
    const string PrefabPath = "Assets/Prefabs/Cockpit.prefab";

    // Pilot's eye in the model's own mesh space (glTF mesh units: +Y = forward, +Z = up), estimated from the
    // geometry: above the instrument panel ("blackmetal", ~1.1 m ahead) and under the canopy.
    static readonly Vector3 EyeMesh = new Vector3(0f, -0.3f, 2.47f);

    [MenuItem("Lab6/Build Cockpit")]
    public static GameObject BuildCockpit()
    {
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (source == null)
        {
            Debug.LogError("[Lab6] Missing cockpit model " + ModelPath);
            return null;
        }
        Directory.CreateDirectory(MatDir);
        var spark = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/UI/Spark.png");
        var font = AssetDatabase.LoadAssetAtPath<Font>("Assets/Fonts/Rajdhani-Regular.ttf");

        var root = new GameObject("Cockpit");
        var eye = new GameObject("PilotEye").transform;
        eye.SetParent(root.transform, false);
        var shake = new GameObject("Shake").transform;
        shake.SetParent(root.transform, false);

        // --- the model, re-oriented so that the pilot's eye sits at the origin looking along +Z
        var model = (GameObject)PrefabUtility.InstantiatePrefab(source);
        PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        model.name = "XWingCockpit";
        model.transform.SetParent(shake, false);
        var reference = FindPart(model, "cockpit_1") ?? FindPart(model, "console");
        if (reference == null) reference = model.GetComponentInChildren<MeshRenderer>().transform;
        // mesh-space axes -> world (glTFast mirrors X when converting to Unity's left-handed space)
        Vector3 fwd = reference.TransformDirection(Vector3.up).normalized;
        Vector3 up = reference.TransformDirection(Vector3.forward).normalized;
        Vector3 eyeWorld = reference.TransformPoint(EyeMesh);
        float unit = reference.TransformVector(Vector3.up).magnitude;   // world size of one mesh unit
        // rotate so fwd -> +Z, up -> +Y, scale to metres, move the eye to the origin
        Quaternion fix = Quaternion.Inverse(Quaternion.LookRotation(fwd, up));
        model.transform.rotation = fix * model.transform.rotation;
        model.transform.localScale *= 1f / Mathf.Max(1e-6f, unit);
        eyeWorld = reference.TransformPoint(EyeMesh);
        model.transform.position -= eyeWorld;
        // no canopy glass - it only fogged the view
        var glass = FindPart(model, "windows");
        if (glass != null) Object.DestroyImmediate(glass.gameObject);
        // the model's own bright red emissive lamps were distracting - swap them for a dim red material
        var dimRed = DimMat();
        foreach (var r in model.GetComponentsInChildren<Renderer>())
            if (r.sharedMaterial != null && r.sharedMaterial.name.ToLower().Contains("redlight"))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = dimRed;
                r.sharedMaterials = mats;
            }
        foreach (var r in model.GetComponentsInChildren<Renderer>())
        {
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        var c = root.AddComponent<Cockpit>();
        c.pilotEye = eye;
        c.shakeRoot = shake;

        // --- glows over the model's lamps
        var glows = new List<Renderer>();
        var rates = new List<float>();
        var quad = BuiltIn(PrimitiveType.Quad);
        void Glow(Transform part, Color color, float size, float rate)
        {
            if (part == null) return;
            var b = part.GetComponent<Renderer>().bounds;
            var g = new GameObject("Glow " + part.name);
            g.transform.SetParent(shake, false);
            g.transform.position = b.center - Vector3.forward * 0.01f;
            g.transform.rotation = Quaternion.LookRotation(b.center - root.transform.position);   // faces the pilot
            g.transform.localScale = Vector3.one * Mathf.Max(size, b.size.magnitude * 2.2f);
            g.AddComponent<MeshFilter>().sharedMesh = quad;
            var mr = g.AddComponent<MeshRenderer>();
            mr.sharedMaterial = GlowMat("Cockpit_Glow_" + ColorName(color), color, spark);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            glows.Add(mr);
            rates.Add(rate);
        }
        Glow(FindPart(model, "largelight_largeredlight_0"), new Color(0.9f, 0.1f, 0.08f), 0.04f, 0f);
        Glow(FindPart(model, "largelight_001"), new Color(0.4f, 1.2f, 3.5f), 0.07f, 0.7f);
        Glow(FindPart(model, "largelight_002"), new Color(0.4f, 1.2f, 3.5f), 0.07f, 0f);
        Glow(FindPart(model, "largelight_003"), new Color(0.9f, 0.1f, 0.08f), 0.04f, 0f);
        Glow(FindPart(model, "scope"), new Color(2.2f, 0.6f, 0.25f), 0.12f, 0f);
        foreach (var t in model.GetComponentsInChildren<Transform>())
            if (t.name.StartsWith("button_small") && t.GetComponent<Renderer>())
                Glow(t, new Color(0.7f, 0.1f, 0.08f), 0.02f, 0f);
        c.lampGlows = glows.ToArray();
        c.lampBlinkRates = rates.ToArray();

        // --- instrument panel position (used to place the holographic displays)
        var panel = FindPart(model, "blackmetal");
        Bounds pb = panel != null ? panel.GetComponent<Renderer>().bounds : new Bounds(new Vector3(0f, -0.25f, 1.1f), new Vector3(0.7f, 0.26f, 0.7f));
        float dispY = pb.max.y + 0.035f;
        float dispZ = Mathf.Max(0.45f, pb.min.z - 0.03f);

        // (no separate TARGET lamp - it was too distracting; the TARGET text on the display stays)

        // --- two holographic displays (world-space canvases, glowing text)
        var uiMat = UiGlowMat();
        var graphics = new List<Graphic>();
        Color holo = new Color(0.55f, 0.85f, 1f, 0.95f);
        var left = Display(shake, "Display Left", new Vector3(-0.17f, dispY, dispZ), font, uiMat);
        var right = Display(shake, "Display Right", new Vector3(0.17f, dispY, dispZ), font, uiMat);
        c.speedText = Text(left, "Speed", "0 M/S", 46, new Vector2(0, 40), holo, font, uiMat, graphics);
        c.speedBar = Bar(left, "Speed Bar", new Vector2(0, 0), holo, uiMat, graphics);
        c.shieldsText = Text(left, "Shields", "SHIELDS 3/3", 34, new Vector2(0, -40), holo, font, uiMat, graphics);
        c.scoreText = Text(right, "Score", "000000", 46, new Vector2(0, 40), holo, font, uiMat, graphics);
        c.progressBar = Bar(right, "Progress Bar", new Vector2(0, 0), holo, uiMat, graphics);
        c.progressText = Text(right, "Progress", "ROUTE 0%", 34, new Vector2(0, -40), holo, font, uiMat, graphics);
        c.targetText = Text(left, "Target", "", 30, new Vector2(0, 80), new Color(1f, 0.4f, 0.3f), font, uiMat, graphics);
        // artificial horizon line on the right display
        var hz = new GameObject("Horizon", typeof(RectTransform)).GetComponent<RectTransform>();
        hz.SetParent(right, false);
        hz.sizeDelta = new Vector2(150, 2);
        hz.anchoredPosition = new Vector2(0, 85);
        var hzImg = hz.gameObject.AddComponent<Image>();
        hzImg.color = new Color(holo.r, holo.g, holo.b, 0.6f);
        hzImg.material = uiMat;
        graphics.Add(hzImg);
        c.horizon = hz;
        c.displayGraphics = graphics.ToArray();

        // --- soft interior light so the cockpit is never pitch black
        var lg = new GameObject("Interior Light");
        lg.transform.SetParent(root.transform, false);
        lg.transform.localPosition = new Vector3(0f, 0.15f, 0.35f);
        var light = lg.AddComponent<Light>();
        light.type = LightType.Point;
        light.range = 1.6f;
        light.intensity = 0.6f;
        light.shadows = LightShadows.None;
        c.interiorLight = light;

        var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        Debug.Log("[Lab6] Cockpit built: " + PrefabPath);
        return prefab;
    }

    static Transform FindPart(GameObject model, string startsWith)
    {
        foreach (var t in model.GetComponentsInChildren<Transform>())
            if (t.name.StartsWith(startsWith) && t.GetComponent<Renderer>() != null) return t;
        return null;
    }

    static Mesh BuiltIn(PrimitiveType type)
    {
        var tmp = GameObject.CreatePrimitive(type);
        var m = tmp.GetComponent<MeshFilter>().sharedMesh;
        Object.DestroyImmediate(tmp);
        return m;
    }

    static string ColorName(Color c) => $"{Mathf.RoundToInt(c.r * 10)}_{Mathf.RoundToInt(c.g * 10)}_{Mathf.RoundToInt(c.b * 10)}";

    static Material GlowMat(string name, Color hdr, Texture2D tex)
    {
        string path = $"{MatDir}/{name}.mat";
        var sh = Shader.Find("Lab6/Glow");
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh;
        m.SetColor("_Color", hdr);
        m.SetTexture("_MainTex", tex);
        m.SetFloat("_Fresnel", 0f);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material DimMat()
    {
        string path = $"{MatDir}/Cockpit_DimRedLamp.mat";
        var sh = Shader.Find("Universal Render Pipeline/Lit");
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh;
        m.SetColor("_BaseColor", new Color(0.25f, 0.04f, 0.03f));
        m.SetFloat("_Smoothness", 0.7f);
        m.SetColor("_EmissionColor", new Color(0.35f, 0.04f, 0.03f));
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material UiGlowMat()
    {
        string path = $"{MatDir}/Cockpit_Display.mat";
        var sh = Shader.Find("Lab6/UIGlow");
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh;
        m.SetFloat("_Brightness", 2.2f);
        EditorUtility.SetDirty(m);
        return m;
    }

    // World-space canvas 300x220 px = 0.15 x 0.11 m, tilted back towards the pilot
    static RectTransform Display(Transform parent, string name, Vector3 pos, Font font, Material mat)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        rt.sizeDelta = new Vector2(300, 220);
        rt.localScale = Vector3.one * 0.0005f;
        rt.localPosition = pos;
        rt.localRotation = Quaternion.LookRotation(pos - new Vector3(0f, 0.05f, 0f)) ;
        var bg = go.AddComponent<Image>();
        bg.color = new Color(0.1f, 0.35f, 0.6f, 0.12f);
        bg.material = mat;
        bg.raycastTarget = false;
        return rt;
    }

    static Text Text(Transform parent, string name, string text, int size, Vector2 pos, Color color, Font font, Material mat, List<Graphic> list)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.sizeDelta = new Vector2(290, 60);
        rt.anchoredPosition = pos;
        var t = go.AddComponent<Text>();
        t.font = font;
        t.fontSize = size;
        t.text = text;
        t.color = color;
        t.alignment = TextAnchor.MiddleCenter;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.material = mat;
        t.raycastTarget = false;
        list.Add(t);
        return t;
    }

    static RectTransform Bar(Transform parent, string name, Vector2 pos, Color color, Material mat, List<Graphic> list)
    {
        var bg = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        bg.SetParent(parent, false);
        bg.sizeDelta = new Vector2(240, 6);
        bg.anchoredPosition = pos;
        var bi = bg.gameObject.AddComponent<Image>();
        bi.color = new Color(color.r, color.g, color.b, 0.2f);
        bi.material = mat;
        list.Add(bi);
        var fill = new GameObject("Fill", typeof(RectTransform)).GetComponent<RectTransform>();
        fill.SetParent(bg, false);
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = new Vector2(0.5f, 1f);
        fill.offsetMin = fill.offsetMax = Vector2.zero;
        var fi = fill.gameObject.AddComponent<Image>();
        fi.color = color;
        fi.material = mat;
        list.Add(fi);
        return fill;
    }
}
