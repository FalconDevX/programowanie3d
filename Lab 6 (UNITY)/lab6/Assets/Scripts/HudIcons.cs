using UnityEngine;

// Procedurally drawn HUD icons (white, anti-aliased; tinted by the Image colour):
//  Tie()      - TIE fighter seen from the front: ball cockpit, struts, two hexagonal wing panels
//  Brackets() - four target corners (9-sliced, so it scales to any size without thickening the lines)
//  Chevron()  - a pointer triangle (points up; rotated by the HUD)
public static class HudIcons
{
    // signed distance helpers (pixels)
    static float Seg(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 pa = p - a, ba = b - a;
        float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / ba.sqrMagnitude);
        return (pa - ba * h).magnitude;
    }

    static float Hex(Vector2 p, float w, float h)   // tall hexagon outline distance (|d| = to the edge)
    {
        Vector2[] v =
        {
            new Vector2(0f, h), new Vector2(w, h * 0.5f), new Vector2(w, -h * 0.5f),
            new Vector2(0f, -h), new Vector2(-w, -h * 0.5f), new Vector2(-w, h * 0.5f),
        };
        float d = float.MaxValue;
        for (int i = 0; i < 6; i++) d = Mathf.Min(d, Seg(p, v[i], v[(i + 1) % 6]));
        return d;
    }

    static Sprite Make(int w, int h, System.Func<Vector2, float> alpha, Vector4 border = default)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                // 4x supersampling for smooth edges
                float a = 0f;
                for (int s = 0; s < 4; s++)
                    a += alpha(new Vector2(x + 0.25f + 0.5f * (s & 1), y + 0.25f + 0.5f * (s >> 1)));
                px[y * w + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a / 4f));
            }
        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
    }

    public static Sprite Tie()
    {
        const int W = 96, H = 80;
        Vector2 c = new Vector2(W, H) * 0.5f;
        return Make(W, H, p =>
        {
            Vector2 q = p - c;
            float line = 2.6f;
            float a = 0f;
            // wing panels: hexagon outlines with a vertical spar and a faint fill
            for (int s = -1; s <= 1; s += 2)
            {
                Vector2 wp = q - new Vector2(s * 38f, 0f);
                float hex = Hex(wp, 8f, 36f);
                a = Mathf.Max(a, Mathf.Clamp01(line - hex));
                bool inside = Mathf.Abs(wp.x) < 8f && Mathf.Abs(wp.y) < 36f - Mathf.Abs(wp.x) * 2.25f;
                if (inside) a = Mathf.Max(a, 0.28f);
                a = Mathf.Max(a, Mathf.Clamp01(line - Seg(wp, new Vector2(0f, -34f), new Vector2(0f, 34f))));
            }
            // struts
            a = Mathf.Max(a, Mathf.Clamp01(3.2f - Seg(q, new Vector2(-30f, 0f), new Vector2(30f, 0f))));
            // ball cockpit: ring + filled core + window spokes
            float r = q.magnitude;
            a = Mathf.Max(a, Mathf.Clamp01(1.5f - Mathf.Abs(r - 12f) + 1.2f));
            if (r < 12f) a = Mathf.Max(a, 0.35f);
            if (r < 5f) a = Mathf.Max(a, Mathf.Clamp01(5.5f - r));
            return a;
        });
    }

    public static Sprite Brackets()
    {
        const int N = 64, arm = 18;
        const float t = 3f;
        return Make(N, N, p =>
        {
            float a = 0f;
            for (int sx = 0; sx < 2; sx++)
                for (int sy = 0; sy < 2; sy++)
                {
                    Vector2 corner = new Vector2(sx == 0 ? 2f : N - 2f, sy == 0 ? 2f : N - 2f);
                    Vector2 dx = new Vector2(sx == 0 ? arm : -arm, 0f), dy = new Vector2(0f, sy == 0 ? arm : -arm);
                    a = Mathf.Max(a, Mathf.Clamp01(t * 0.5f + 0.5f - Mathf.Min(Seg(p, corner, corner + dx), Seg(p, corner, corner + dy))));
                }
            return a;
        }, new Vector4(24, 24, 24, 24));
    }

    public static Sprite Chevron()
    {
        const int N = 48;
        Vector2 top = new Vector2(N * 0.5f, N - 6f), l = new Vector2(6f, 10f), r = new Vector2(N - 6f, 10f), notch = new Vector2(N * 0.5f, 20f);
        return Make(N, N, p =>
        {
            // filled arrow head with a notch at the back
            float Cr(Vector2 a, Vector2 b) => (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
            bool In(Vector2 a, Vector2 b, Vector2 c)
            {
                float d1 = Cr(a, b), d2 = Cr(b, c), d3 = Cr(c, a);
                return (d1 >= 0f && d2 >= 0f && d3 >= 0f) || (d1 <= 0f && d2 <= 0f && d3 <= 0f);
            }
            bool inside = In(top, r, notch) || In(top, notch, l);
            float edge = Mathf.Min(Mathf.Min(Seg(p, top, r), Seg(p, r, notch)), Mathf.Min(Seg(p, notch, l), Seg(p, l, top)));
            return inside ? 1f : Mathf.Clamp01(1f - edge);
        });
    }
}
