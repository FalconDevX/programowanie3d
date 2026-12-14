using System.Collections.Generic;
using UnityEngine;

// Laser hit marks on rocks: a dark burnt crater (alpha-blended, sun-lit dust material made darker) with a hot
// orange glow in its centre that cools down in about a second. The mark sticks to the rock (it turns with it)
// and slowly fades out after ~25 s. Pooled, at most MaxMarks at once (the oldest is reused).
public class ScorchMark : MonoBehaviour
{
    public float born;
    public Renderer burn, glow;
}

public static class ScorchMarks
{
    const int MaxMarks = 160;
    const float Life = 25f, FadeTime = 5f, GlowTime = 1.2f;
    static readonly List<ScorchMark> live = new List<ScorchMark>();
    static Material burnMat, glowMat;
    static Mesh quad;
    static MaterialPropertyBlock mpb;
    static Updater updater;

    class Updater : MonoBehaviour
    {
        void LateUpdate() => Tick();
    }

    static bool Init()
    {
        if (burnMat != null && updater != null) return true;
        var dust = Resources.Load<Material>("Lab6_Dust");
        var glow = Effects.I != null ? Effects.I.particleMaterial : null;
        if (dust == null) return false;
        var tex = BurnTexture();
        burnMat = new Material(dust) { name = "Scorch" };
        // a mark on a surface must not fade where it touches the rock (soft particles) or near the camera
        burnMat.DisableKeyword("_SOFTPARTICLES_ON");
        burnMat.DisableKeyword("_FADING_ON");
        if (burnMat.HasProperty("_SoftParticlesEnabled")) burnMat.SetFloat("_SoftParticlesEnabled", 0f);
        if (burnMat.HasProperty("_CameraFadingEnabled")) burnMat.SetFloat("_CameraFadingEnabled", 0f);
        if (burnMat.HasProperty("_BaseMap")) burnMat.SetTexture("_BaseMap", tex);
        burnMat.mainTexture = tex;
        burnMat.renderQueue = 2460;   // after the opaque rocks, before the other transparent effects
        if (glow != null)
        {
            glowMat = new Material(glow) { name = "Scorch Glow" };
            glowMat.mainTexture = GlowTexture();
            if (glowMat.HasProperty("_Fresnel")) glowMat.SetFloat("_Fresnel", 0f);
        }
        quad = Quad();
        mpb = new MaterialPropertyBlock();
        updater = new GameObject("Scorch Marks").AddComponent<Updater>();
        return true;
    }

    // a laser bolt hit rock 'rock' at 'point' with surface normal 'normal'
    public static void Add(Transform rock, Vector3 point, Vector3 normal)
    {
        if (rock == null || !Init()) return;
        ScorchMark m;
        if (live.Count >= MaxMarks) { m = live[0]; live.RemoveAt(0); }
        else m = Create();
        if (m == null) return;
        var t = m.transform;
        t.SetParent(null, false);
        float size = Random.Range(0.9f, 1.5f);
        t.SetPositionAndRotation(point + normal * 0.06f, Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f)));
        t.localScale = Vector3.one * size;
        t.SetParent(rock, true);   // sticks to the (turning) rock
        m.born = Time.time;
        m.gameObject.SetActive(true);
        live.Add(m);
        Apply(m, 0f);
    }

    // the rock is gone (destroyed / back to the pool): its marks go too
    public static void Clear(Transform rock)
    {
        if (rock == null) return;
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var m = live[i];
            if (m == null) { live.RemoveAt(i); continue; }
            if (m.transform.parent == rock) { m.transform.SetParent(null, false); m.gameObject.SetActive(false); live.RemoveAt(i); free.Push(m); }
        }
    }

    static readonly Stack<ScorchMark> free = new Stack<ScorchMark>();

    static ScorchMark Create()
    {
        if (free.Count > 0) return free.Pop();
        var go = new GameObject("Scorch");
        var m = go.AddComponent<ScorchMark>();
        m.burn = Part(go.transform, "Burn", burnMat, 1f);
        if (glowMat != null) m.glow = Part(go.transform, "Glow", glowMat, 0.7f);
        return m;
    }

    static Renderer Part(Transform parent, string name, Material mat, float scale)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localScale = Vector3.one * scale;
        go.transform.localPosition = new Vector3(0f, 0f, name == "Glow" ? -0.02f : 0f);
        go.AddComponent<MeshFilter>().sharedMesh = quad;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return r;
    }

    static void Tick()
    {
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var m = live[i];
            if (m == null || m.transform.parent == null || !m.transform.parent.gameObject.activeInHierarchy)
            {
                if (m != null) { m.transform.SetParent(null, false); m.gameObject.SetActive(false); free.Push(m); }
                live.RemoveAt(i);
                continue;
            }
            float age = Time.time - m.born;
            if (age > Life) { m.transform.SetParent(null, false); m.gameObject.SetActive(false); live.RemoveAt(i); free.Push(m); continue; }
            Apply(m, age);
        }
    }

    static void Apply(ScorchMark m, float age)
    {
        float fade = 1f - Mathf.Clamp01((age - (Life - FadeTime)) / FadeTime);
        mpb.Clear();
        mpb.SetColor("_BaseColor", new Color(0.08f, 0.07f, 0.065f, 0.9f * fade));
        mpb.SetColor("_Color", new Color(0.08f, 0.07f, 0.065f, 0.9f * fade));
        m.burn.SetPropertyBlock(mpb);
        if (m.glow != null)
        {
            float g = Mathf.Clamp01(1f - age / GlowTime);
            g *= g;
            m.glow.enabled = g > 0.01f;
            mpb.Clear();
            mpb.SetColor("_Color", new Color(3.2f, 1.1f, 0.35f, 1f) * g);
            m.glow.SetPropertyBlock(mpb);
        }
    }

    static Mesh Quad()
    {
        var mesh = new Mesh { name = "Scorch Quad" };
        mesh.vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f) };
        mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
        mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
        mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
        mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
        mesh.RecalculateBounds();
        return mesh;
    }

    // irregular dark crater: dense in the middle, ragged edge with splatter
    static Texture2D BurnTexture()
    {
        const int N = 128;
        var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[N * N];
        float seed = Random.value * 100f;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = x / (N - 1f) * 2f - 1f, v = y / (N - 1f) * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float ang = Mathf.Atan2(v, u);
                float ragged = 0.55f + 0.15f * Mathf.PerlinNoise(Mathf.Cos(ang) * 2f + seed, Mathf.Sin(ang) * 2f + seed)
                               + 0.1f * Mathf.PerlinNoise(u * 6f + seed, v * 6f);
                float a = Mathf.Clamp01((ragged - r) * 6f);
                float speck = Mathf.PerlinNoise(u * 14f + seed, v * 14f) > 0.68f && r < 0.95f ? 0.5f * (1f - r) : 0f;
                a = Mathf.Max(a, speck);
                float shade = Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(r / ragged));   // darkest in the middle
                px[y * N + x] = new Color(shade, shade, shade, a);
            }
        t.SetPixels(px);
        t.Apply(true);
        return t;
    }

    static Texture2D GlowTexture()
    {
        const int N = 64;
        var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = x / (N - 1f) * 2f - 1f, v = y / (N - 1f) * 2f - 1f;
                float c = Mathf.Exp(-(u * u + v * v) * 9f);
                px[y * N + x] = new Color(c, c, c, c);
            }
        t.SetPixels(px);
        t.Apply(true);
        return t;
    }
}
