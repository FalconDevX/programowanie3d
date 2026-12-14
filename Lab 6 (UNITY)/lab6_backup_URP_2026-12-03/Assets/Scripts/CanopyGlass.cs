using UnityEngine;

// Cockpit canopy glass (ULTRA quality only): not perfectly clean - fine scratches, a few long scuffs, smudges
// and dust specks. They are almost invisible most of the time and light up when the star is in front of you
// (the scratches catch the light), like on a real worn canopy. An additive sheet just past the instrument
// panel, so the panel itself stays clean.
public class CanopyGlass : MonoBehaviour
{
    Renderer sheet;
    Material mat;
    Transform eye;
    Light sun;
    static Texture2D tex;

    public static void Attach(Transform cockpit, Transform eye)
    {
        var g = cockpit.gameObject.AddComponent<CanopyGlass>();
        g.eye = eye != null ? eye : cockpit;
    }

    void Start()
    {
        var glow = Effects.I != null ? Effects.I.particleMaterial : null;
        if (glow == null) { enabled = false; return; }
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "Canopy Glass";
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(transform, false);
        // in the pilot's eye frame: 1.45 m ahead, a little up, big enough to cover the whole view
        go.transform.position = eye.position + eye.forward * 1.45f + eye.up * 0.15f;
        go.transform.rotation = eye.rotation;
        go.transform.localScale = new Vector3(4.2f, 2.6f, 1f) / Mathf.Max(1e-3f, transform.lossyScale.x);
        sheet = go.GetComponent<MeshRenderer>();
        sheet.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        sheet.receiveShadows = false;
        mat = new Material(glow) { name = "Canopy Glass" };
        if (tex == null) tex = MakeTexture();
        mat.mainTexture = tex;
        if (mat.HasProperty("_Fresnel")) mat.SetFloat("_Fresnel", 0f);
        sheet.sharedMaterial = mat;
        Settings.Changed += Refresh;
        Refresh();
    }

    void OnDestroy() => Settings.Changed -= Refresh;

    void Refresh()
    {
        if (sheet != null) sheet.enabled = Settings.Quality >= 3;
    }

    void LateUpdate()
    {
        if (sheet == null || !sheet.enabled) return;
        if (sun == null)
        {
            sun = RenderSettings.sun;
            if (sun == null)
                foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (l.type == LightType.Directional) { sun = l; break; }
        }
        // the light of the star coming through the glass: strongest looking towards it
        float facing = sun != null ? Mathf.Clamp01(Vector3.Dot(eye.forward, -sun.transform.forward)) : 0f;
        float k = 0.05f + 0.75f * Mathf.Pow(facing, 3f);
        Color c = (sun != null ? sun.color : Color.white) * k;
        mat.SetColor("_Color", new Color(c.r, c.g, c.b, 1f));
    }

    static Texture2D MakeTexture()
    {
        const int W = 1024, H = 640;
        var a = new float[W * H];
        var rng = new System.Random(77);
        float R() => (float)rng.NextDouble();

        void Line(float x0, float y0, float x1, float y1, float w, float s)
        {
            int n = (int)(Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0)) * 1.5f) + 1;
            for (int i = 0; i <= n; i++)
            {
                float t = i / (float)n;
                float x = Mathf.Lerp(x0, x1, t), y = Mathf.Lerp(y0, y1, t);
                float fade = Mathf.Sin(t * Mathf.PI) * (0.6f + 0.4f * Mathf.PerlinNoise(t * 8f, x0 * 0.01f));   // thinner at the ends, broken up
                int r = Mathf.CeilToInt(w);
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        int px = (int)x + dx, py = (int)y + dy;
                        if (px < 0 || py < 0 || px >= W || py >= H) continue;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        float v = Mathf.Clamp01(w - d + 0.5f) * s * fade;
                        int k = py * W + px;
                        if (v > a[k]) a[k] = v;
                    }
            }
        }

        // many fine hairline scratches, mostly in one wiping direction (cleaning marks), denser near the edges
        for (int i = 0; i < 420; i++)
        {
            float x = R() * W, y = R() * H;
            float edge = Mathf.Max(Mathf.Abs(x / W - 0.5f), Mathf.Abs(y / H - 0.5f)) * 2f;
            if (R() > 0.35f + 0.65f * edge) continue;
            float ang = (R() < 0.7f ? 0.35f : R() * Mathf.PI) + (R() - 0.5f) * 0.4f;
            float len = 15f + R() * 90f;
            Line(x, y, x + Mathf.Cos(ang) * len, y + Mathf.Sin(ang) * len, 0.5f, 0.35f + 0.4f * R());
        }
        // a few long scuffs
        for (int i = 0; i < 9; i++)
        {
            float x = R() * W, y = R() * H, ang = R() * Mathf.PI, len = 150f + R() * 300f;
            Line(x, y, x + Mathf.Cos(ang) * len, y + Mathf.Sin(ang) * len, 0.8f, 0.6f + 0.3f * R());
        }
        // smudges, a haze towards the frame, dust specks
        var px = new Color[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float u = x / (float)W, v = y / (float)H;
                float smudge = Mathf.Clamp01(Mathf.PerlinNoise(u * 5f + 3.1f, v * 3f + 7.7f) * 1.6f - 0.85f) * 0.22f;
                float edge = Mathf.Max(Mathf.Abs(u - 0.5f), Mathf.Abs(v - 0.5f)) * 2f;
                float haze = Mathf.SmoothStep(0.55f, 1f, edge) * 0.1f;
                float speck = R() < 0.0009f ? 0.5f + 0.5f * R() : 0f;
                float val = Mathf.Clamp01(a[y * W + x] + smudge + haze + speck);
                // fade the whole sheet out at its borders (no visible quad edge)
                float border = Mathf.Clamp01(Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v)) * 25f);
                val *= border;
                px[y * W + x] = new Color(val, val, val, val);
            }
        var t = new Texture2D(W, H, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
        t.SetPixels(px);
        t.Apply(true);
        return t;
    }
}
