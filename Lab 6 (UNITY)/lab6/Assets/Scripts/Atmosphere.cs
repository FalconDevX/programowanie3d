using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// The look of the asteroid field: a cold teal haze in which distant rocks dissolve, a strong sun shining
// through the field from ahead (back-lit rocks with bright rims, dark cool shadow sides), a soft glare around
// the sun, volumetric-looking light shafts that fall between the rocks and drifting dust.
// Quality scales the expensive parts: LOW/MEDIUM - haze + lighting, HIGH - + light shafts,
// ULTRA - many shafts, bigger glare, denser dust, 4x MSAA, longer and softer shadows.
public class Atmosphere : MonoBehaviour
{
    // direction TOWARDS the sun: ahead of the ship (+Z), up and to the right - the field is back-lit
    // (a level can override the palette and the sun direction - see LevelDefinition.haze / light / sunDir / fog)
    Vector3 SunDir = new Vector3(0.42f, 0.36f, 1f).normalized;
    Color Haze = new Color(0.16f, 0.25f, 0.29f);
    Color SunLight = new Color(0.86f, 0.97f, 1f);
    bool warm;              // custom (warm, golden) palette instead of the teal one
    Color rayColor = new Color(0.55f, 0.85f, 0.95f);
    Transform flare;        // star-shaped lens flare on the sun (warm levels)

    Light sun, fill;
    Transform cam;
    PlayerShip player;
    LevelDefinition level;
    Material glow;
    Transform hazeSphere, glare;
    Material rayMat;
    readonly List<Transform> rays = new List<Transform>();
    readonly List<float> rayAlpha = new List<float>();
    MaterialPropertyBlock mpb;
    ParticleSystem dust;
    float dustBaseRate;
    int quality = -1;

    // defaults of the render pipeline asset (restored when leaving ULTRA)
    static int baseMsaa = -1;
    static float baseShadowDistance;
    static int baseShadowRes, baseCascades;

    public static Atmosphere Create(LevelDefinition level, Light sun, Transform cam, PlayerShip player, Material glow)
    {
        var a = new GameObject("Atmosphere").AddComponent<Atmosphere>();
        a.level = level;
        a.sun = sun;
        a.cam = cam;
        a.player = player;
        a.glow = glow;
        a.Setup();
        return a;
    }

    void Setup()
    {
        mpb = new MaterialPropertyBlock();
        Color tint = Color.Lerp(Color.white, level.sunColor, 0.25f);
        warm = level.haze.a > 0f;
        if (warm)
        {
            Haze = level.haze;
            SunLight = level.light;
            rayColor = new Color(1f, 0.8f, 0.5f);
            tint = Color.white;
        }
        if (level.sunDir.sqrMagnitude > 0f) SunDir = level.sunDir.normalized;

        // ---- fog: rocks fade into the haze with distance (also hides the streaming edge of the field)
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = Haze * tint * (warm ? 1f : 0.7f);
        RenderSettings.fogDensity = level.fog > 0f ? level.fog : 0.0034f;

        // ---- cool ambient: shadow sides stay readable but dark and blue-green
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = warm ? new Color(0.1f, 0.085f, 0.065f) : new Color(0.30f, 0.42f, 0.47f);
        RenderSettings.ambientEquatorColor = warm ? new Color(0.055f, 0.045f, 0.035f) : new Color(0.17f, 0.24f, 0.27f);
        RenderSettings.ambientGroundColor = warm ? new Color(0.05f, 0.04f, 0.035f) : new Color(0.07f, 0.09f, 0.11f);
        RenderSettings.ambientIntensity = 1f;

        // ---- key light: the sun ahead, shining back towards the ship
        if (sun != null)
        {
            sun.transform.rotation = Quaternion.LookRotation(-SunDir, Vector3.up);
            sun.color = SunLight * tint;
            sun.intensity = warm ? 3.6f : 3.2f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.85f;
            RenderSettings.sun = sun;
        }
        // ---- fill: a weak teal light from behind the ship, so the faces you see aren't pitch black
        fill = new GameObject("Fill Light").AddComponent<Light>();
        fill.transform.SetParent(transform, false);
        fill.type = LightType.Directional;
        fill.transform.rotation = Quaternion.LookRotation(new Vector3(0.3f, -0.2f, 1f), Vector3.up);
        fill.color = warm ? new Color(0.55f, 0.45f, 0.35f) : new Color(0.45f, 0.75f, 0.85f);
        fill.intensity = warm ? 0.12f : 0.45f;
        fill.shadows = LightShadows.None;

        if (glow != null)
        {
            hazeSphere = HazeSphere();
            glare = Glare();
            if (warm) flare = Flare();
            rayMat = new Material(glow) { name = "Light Shaft" };
            rayMat.mainTexture = ShaftTexture();
            if (rayMat.HasProperty("_Fresnel")) rayMat.SetFloat("_Fresnel", 0f);
        }

        var d = GameObject.Find("Space Dust");
        if (d != null)
        {
            dust = d.GetComponent<ParticleSystem>();
            dustBaseRate = dust.emission.rateOverDistance.constant;
            var m = dust.main;
            m.startColor = warm ? new Color(1f, 0.82f, 0.55f, 0.75f) : new Color(0.75f, 0.92f, 1f, 0.7f);
        }

        Settings.Changed += ApplyQuality;
        ApplyQuality();
    }

    void OnDestroy()
    {
        Settings.Changed -= ApplyQuality;
        SetPipeline(false);
    }

    void ApplyQuality()
    {
        int q = Settings.Quality;
        if (q == quality) return;
        quality = q;
        bool ultra = q >= 3;

        int count = q >= 3 ? 18 : q == 2 ? 7 : 0;
        while (rays.Count < count && rayMat != null) { rays.Add(Shaft()); rayAlpha.Add(0f); }
        for (int i = 0; i < rays.Count; i++) rays[i].gameObject.SetActive(i < count);
        for (int i = 0; i < count; i++) Respawn(i, true);

        if (glare != null) glare.localScale = Vector3.one * (ultra ? 1500f : 1000f);
        if (dust != null)
        {
            var e = dust.emission;
            e.rateOverDistance = dustBaseRate * (ultra ? 2.4f : q == 2 ? 1.4f : 1f);
        }
        if (sun != null) sun.shadows = q >= 1 ? LightShadows.Soft : LightShadows.None;
        SetPipeline(ultra);
    }

    static void SetPipeline(bool ultra)
    {
        if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)) return;
        if (baseMsaa < 0)
        {
            baseMsaa = urp.msaaSampleCount; baseShadowDistance = urp.shadowDistance;
            baseShadowRes = urp.mainLightShadowmapResolution; baseCascades = urp.shadowCascadeCount;
        }
        urp.msaaSampleCount = ultra ? 4 : baseMsaa;
        urp.shadowDistance = ultra ? Mathf.Max(baseShadowDistance, 220f) : baseShadowDistance;
        // sharper, steadier rock self-shadowing on ULTRA
        urp.mainLightShadowmapResolution = ultra ? Mathf.Max(baseShadowRes, 4096) : baseShadowRes;
        urp.shadowCascadeCount = ultra ? Mathf.Max(baseCascades, 4) : baseCascades;
    }

    void LateUpdate()
    {
        if (cam == null) return;
        Vector3 c = cam.position;
        if (hazeSphere != null) hazeSphere.position = c;
        if (glare != null)
        {
            glare.position = c + SunDir * 1800f;
            glare.rotation = Quaternion.LookRotation(glare.position - c);
        }
        if (flare != null)
        {
            flare.position = c + SunDir * 1750f;
            flare.rotation = Quaternion.LookRotation(flare.position - c, cam.up);
        }

        Vector3 pp = player != null ? player.transform.position : c;
        for (int i = 0; i < rays.Count; i++)
        {
            var r = rays[i];
            if (!r.gameObject.activeSelf) continue;
            if (r.position.z < pp.z - 30f) Respawn(i, false);

            // billboard around its own long axis (the sun direction), so it always shows its broad side
            Vector3 to = c - r.position;
            Vector3 fwd = to - SunDir * Vector3.Dot(to, SunDir);
            if (fwd.sqrMagnitude > 1e-4f) r.rotation = Quaternion.LookRotation(fwd.normalized, SunDir);

            // fade out when close (no flat planes in your face) and when looking along the shaft
            float dist = to.magnitude;
            float near = Mathf.SmoothStep(0f, 1f, (dist - 25f) / 60f);
            float side = Mathf.Clamp01(fwd.magnitude / Mathf.Max(1f, dist) * 1.6f);
            float a = rayAlpha[i] * near * side;
            mpb.SetColor("_Color", new Color(rayColor.r, rayColor.g, rayColor.b, a));
            r.GetComponent<MeshRenderer>().SetPropertyBlock(mpb);
        }
    }

    void Respawn(int i, bool anywhere)
    {
        Vector3 pp = player != null ? player.transform.position : Vector3.zero;
        float z = anywhere ? Random.Range(30f, 380f) : Random.Range(250f, 400f);
        rays[i].position = new Vector3(Random.Range(-140f, 140f), Random.Range(-90f, 90f), pp.z + z);
        float w = Random.Range(5f, 22f);
        rays[i].localScale = new Vector3(w, Random.Range(260f, 520f), 1f);
        rayAlpha[i] = Random.Range(0.05f, 0.14f);
    }

    // ---- pieces

    Transform Shaft()
    {
        var go = new GameObject("Light Shaft");
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = QuadMesh();
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = rayMat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go.transform;
    }

    static Mesh quad;
    static Mesh QuadMesh()
    {
        if (quad != null) return quad;
        quad = new Mesh { name = "Shaft Quad" };
        quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) };
        quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
        quad.colors = new[] { Color.white, Color.white, Color.white, Color.white };
        quad.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
        quad.triangles = new[] { 0, 2, 1, 1, 2, 3 };
        quad.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
        return quad;
    }

    // soft shaft: bright core across the width, fading in from the sun side and out at the far end, with streaks
    static Texture2D ShaftTexture()
    {
        const int W = 64, H = 256;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color[W * H];
        var rng = new System.Random(7);
        var streak = new float[W];
        for (int x = 0; x < W; x++) streak[x] = 0.7f + 0.3f * (float)rng.NextDouble();
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float u = x / (W - 1f) * 2f - 1f, v = y / (H - 1f);
                float across = Mathf.Exp(-u * u * 3.5f) * Mathf.Lerp(streak[x], 1f, 0.5f);
                float along = Mathf.SmoothStep(0f, 1f, v / 0.25f) * Mathf.SmoothStep(0f, 1f, (1f - v) / 0.5f);
                float c = across * along;
                px[y * W + x] = new Color(c, c, c, 1f);
            }
        tex.SetPixels(px);
        tex.Apply(true);
        return tex;
    }

    // huge inverted sphere around the camera: teal haze on the sky, brightest towards the sun.
    // It sits far away and doesn't write depth, so rocks in front of it hide it - it only tints the sky.
    Transform HazeSphere()
    {
        const int Lon = 48, Lat = 24;
        var v = new List<Vector3>();
        var col = new List<Color>();
        var tri = new List<int>();
        for (int j = 0; j <= Lat; j++)
            for (int i = 0; i <= Lon; i++)
            {
                float th = j / (float)Lat * Mathf.PI, ph = i / (float)Lon * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                v.Add(d);
                float s = Mathf.Max(0f, Vector3.Dot(d, SunDir));
                float k = 0.32f + 0.35f * Mathf.Pow(s, 2f) + 1.2f * Mathf.Pow(s, 12f);
                col.Add(new Color(1f, 1f, 1f, k));
                if (i < Lon && j < Lat)
                {
                    int a = j * (Lon + 1) + i, b = a + 1, c = a + Lon + 1, e = c + 1;
                    tri.AddRange(new[] { a, b, c, b, e, c });
                }
            }
        var m = new Mesh { name = "Haze Sphere" };
        m.SetVertices(v);
        m.SetColors(col);
        m.SetUVs(0, new List<Vector2>(new Vector2[v.Count]));
        m.SetTriangles(tri, 0);
        m.RecalculateNormals();

        var go = new GameObject("Haze Sky");
        go.transform.SetParent(transform, false);
        go.transform.localScale = Vector3.one * 3000f;
        go.AddComponent<MeshFilter>().sharedMesh = m;
        var r = go.AddComponent<MeshRenderer>();
        var mat = new Material(glow) { name = "Haze Sky", renderQueue = 2900 };
        mat.mainTexture = Texture2D.whiteTexture;
        mat.SetColor("_Color", warm ? Haze * 1.1f : Haze * 1.0f);
        if (mat.HasProperty("_Fresnel")) mat.SetFloat("_Fresnel", 0f);
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go.transform;
    }

    // bright glare around the sun (a camera-facing quad far away along the sun direction)
    Transform Glare()
    {
        const int S = 128;
        var tex = new Texture2D(S, S, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[S * S];
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float u = x / (S - 1f) * 2f - 1f, w = y / (S - 1f) * 2f - 1f;
                float r = Mathf.Sqrt(u * u + w * w);
                float c = Mathf.Exp(-r * r * 40f) * 2.5f + Mathf.Exp(-r * r * 6f) * 0.5f + Mathf.Exp(-r * 4f) * 0.15f;
                c *= Mathf.Clamp01((1f - r) * 4f);
                px[y * S + x] = new Color(c, c, c, 1f);
            }
        tex.SetPixels(px);
        tex.Apply(true);

        var go = new GameObject("Sun Glare");
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = QuadMesh();
        var rr = go.AddComponent<MeshRenderer>();
        var mat = new Material(glow) { name = "Sun Glare", renderQueue = 2950 };
        mat.mainTexture = tex;
        mat.SetColor("_Color", warm ? new Color(1.7f, 1.35f, 0.9f, 1f) : new Color(1.2f, 1.45f, 1.5f, 1f));
        if (mat.HasProperty("_Fresnel")) mat.SetFloat("_Fresnel", 0f);
        rr.sharedMaterial = mat;
        rr.shadowCastingMode = ShadowCastingMode.Off;
        return go.transform;
    }

    // star-shaped lens flare: a white-hot core with long thin spikes and a faint rainbow ring (camera-aligned quad)
    Transform Flare()
    {
        const int S = 256;
        var tex = new Texture2D(S, S, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[S * S];
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float u = x / (S - 1f) * 2f - 1f, w = y / (S - 1f) * 2f - 1f;
                float r = Mathf.Sqrt(u * u + w * w), a = Mathf.Atan2(w, u);
                float core = Mathf.Exp(-r * r * 900f) * 6f + Mathf.Exp(-r * r * 120f) * 1.2f;
                // 4 main spikes + 4 thinner diagonal ones, fading out along their length
                float s4 = Mathf.Pow(Mathf.Abs(Mathf.Cos(a * 2f)), 260f) * Mathf.Exp(-r * 3.2f) * 1.6f;
                float s8 = Mathf.Pow(Mathf.Abs(Mathf.Sin(a * 2f)), 500f) * Mathf.Exp(-r * 6f) * 0.7f;
                float ring = Mathf.Exp(-Mathf.Pow((r - 0.42f) / 0.03f, 2f)) * 0.05f;
                float c = (core + s4 + s8) * Mathf.Clamp01((1f - r) * 3f);
                var col = new Color(c + ring * 1.4f, c + ring * 0.6f, c + ring * 1.2f, 1f);
                px[y * S + x] = col;
            }
        tex.SetPixels(px);
        tex.Apply(true);

        var go = new GameObject("Sun Flare");
        go.transform.SetParent(transform, false);
        go.transform.localScale = Vector3.one * 900f;
        go.AddComponent<MeshFilter>().sharedMesh = QuadMesh();
        var rr = go.AddComponent<MeshRenderer>();
        var mat = new Material(glow) { name = "Sun Flare", renderQueue = 2960 };
        mat.mainTexture = tex;
        mat.SetColor("_Color", new Color(1.6f, 1.5f, 1.35f, 1f));
        if (mat.HasProperty("_Fresnel")) mat.SetFloat("_Fresnel", 0f);
        rr.sharedMaterial = mat;
        rr.shadowCastingMode = ShadowCastingMode.Off;
        return go.transform;
    }
}
