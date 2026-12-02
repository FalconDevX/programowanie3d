using UnityEngine;

// Visual edge of the invisible flight tube: a faint red force-field grid that only shows up on the part of the
// wall the ship is getting close to, and fades out again when it moves back towards the middle.
// One dynamic cylinder section around the ship; positions follow the tube's radius (incl. the finish funnel),
// vertex colours carry the fade (the Lab6/Glow shader is additive and multiplies by vertex colour).
public class TunnelWall : MonoBehaviour
{
    const int Around = 360;          // segments around the tube
    const int Along = 40;           // rows along the route
    const float HalfLength = 180f;  // metres in front of / behind the ship
    const float ShowFrom = 70f;     // the wall starts to appear this many metres before you touch it
    const float SpotRadius = 110f;  // size of the glowing patch around the closest point

    PlayerShip player;
    FieldSpawner field;
    Mesh mesh;
    Vector3[] verts;
    Color[] cols;
    float shown;

    public static TunnelWall Create(PlayerShip player, FieldSpawner field, Material glow)
    {
        if (glow == null) return null;
        var go = new GameObject("Tunnel Wall");
        var w = go.AddComponent<TunnelWall>();
        w.player = player;
        w.field = field;
        w.Build(glow);
        return w;
    }

    void Build(Material glow)
    {
        mesh = new Mesh { name = "Tunnel Wall" };
        mesh.MarkDynamic();
        int n = (Around + 1) * (Along + 1);
        verts = new Vector3[n];
        cols = new Color[n];
        var uv = new Vector2[n];
        var tris = new int[Around * Along * 6];
        int t = 0;
        for (int j = 0; j <= Along; j++)
            for (int i = 0; i <= Around; i++)
            {
                int k = j * (Around + 1) + i;
                uv[k] = new Vector2(i / (float)Around * 200f, j / (float)Along * (2f * HalfLength / 12f));
                if (i < Around && j < Along)
                {
                    int a = k, b = k + 1, c = k + Around + 1, d = k + Around + 2;
                    tris[t++] = a; tris[t++] = c; tris[t++] = b;
                    tris[t++] = b; tris[t++] = c; tris[t++] = d;
                }
            }
        mesh.vertices = verts;
        mesh.colors = cols;
        mesh.uv = uv;
        mesh.triangles = tris;
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);

        gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = gameObject.AddComponent<MeshRenderer>();
        var m = new Material(glow) { name = "Tunnel Wall" };
        m.mainTexture = GridTexture();
        m.mainTextureScale = Vector2.one;
        if (m.HasProperty("_Color")) m.SetColor("_Color", new Color(2.6f, 0.38f, 0.26f, 1f));
        if (m.HasProperty("_Fresnel")) m.SetFloat("_Fresnel", 0f);
        r.sharedMaterial = m;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
    }

    // soft hexagon-ish grid: thin bright lines with a faint fill
    static Texture2D GridTexture()
    {
        const int S = 128;
        var tex = new Texture2D(S, S, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
        var px = new Color[S * S];
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float u = x / (float)S, v = y / (float)S;
                float dx = Mathf.Min(u, 1f - u), dy = Mathf.Min(v, 1f - v);
                float line = Mathf.Exp(-Mathf.Min(dx, dy) * 60f);
                // diagonal cross lines make the cells look like a force-field lattice
                float diag = Mathf.Abs(Mathf.Repeat(u + v, 1f) - 0.5f);
                line = Mathf.Max(line, 0.45f * Mathf.Exp(-Mathf.Min(diag, 0.5f - diag) * 70f));
                float c = 0.08f + line;
                px[y * S + x] = new Color(c, c, c, 1f);
            }
        tex.SetPixels(px);
        tex.Apply(true);
        return tex;
    }

    void LateUpdate()
    {
        if (player == null || field == null) return;
        Vector3 p = player.transform.position;
        float d = new Vector2(p.x, p.y).magnitude;
        float lim = field.TunnelRadiusAt(p.z);
        // shows as soon as the tube starts easing the ship back (70 % of its radius) and gets stronger to the edge
        // fades in from 60 % of the radius (before the tube starts easing you back), full from 85 %
        float target = player.IsDestroyed || !field.TunnelEnabled ? 0f : Mathf.InverseLerp(lim * 0.6f, lim * 0.85f, d);
        shown = Mathf.MoveTowards(shown, target, Time.deltaTime * 3f);

        var r = GetComponent<MeshRenderer>();
        r.enabled = shown > 0.005f;
        if (!r.enabled) return;

        float pulse = 0.85f + 0.15f * Mathf.Sin(Time.time * 6f);
        float z0 = p.z - HalfLength;
        for (int j = 0; j <= Along; j++)
        {
            float z = z0 + j / (float)Along * 2f * HalfLength;
            float rad = field.TunnelRadiusAt(z);
            for (int i = 0; i <= Around; i++)
            {
                int k = j * (Around + 1) + i;
                float a = i / (float)Around * Mathf.PI * 2f;
                var v = new Vector3(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad, z);
                verts[k] = v;
                float dist = (v - p).magnitude;
                float f = Mathf.Exp(-(dist * dist) / (2f * SpotRadius * SpotRadius));
                float c = Mathf.Clamp01(shown * (0.35f + f) * 1.4f) * pulse;
                cols[k] = new Color(1f, 1f, 1f, c);   // the shader multiplies by rgb * a
            }
        }
        mesh.vertices = verts;
        mesh.colors = cols;
    }
}
