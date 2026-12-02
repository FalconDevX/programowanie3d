using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Logo-style text effect for legacy UI Text: extra letter spacing, a vertical metallic gradient and a light
// sweep that glides across the letters every few seconds.
[RequireComponent(typeof(Text))]
public class TitleEffect : BaseMeshEffect
{
    public float spacing = 20f;                                   // extra space between letters (canvas units)
    public Color top = Color.white;
    public Color bottom = new Color(0.6f, 0.68f, 0.8f);
    public Color shine = new Color(1f, 0.95f, 0.85f);
    public float shineEvery = 4.5f;                               // seconds between sweeps (0 = no sweep)
    public float shineWidth = 0.12f;                              // fraction of the text width

    readonly List<UIVertex> verts = new List<UIVertex>();
    float shinePos = -1f;

    void Update()
    {
        if (shineEvery <= 0f) return;
        float t = Mathf.Repeat(Time.unscaledTime, shineEvery) / 1.1f;   // sweep lasts 1.1 s, then rests
        float pos = t <= 1f ? Mathf.Lerp(-0.2f, 1.2f, t) : -1f;
        if (!Mathf.Approximately(pos, shinePos))
        {
            shinePos = pos;
            graphic.SetVerticesDirty();
        }
    }

    public override void ModifyMesh(VertexHelper vh)
    {
        if (!IsActive()) return;
        verts.Clear();
        vh.GetUIVertexStream(verts);
        if (verts.Count == 0) return;

        // letter spacing: each glyph is 6 vertices (two triangles)
        int glyphs = verts.Count / 6;
        float shift0 = -spacing * (glyphs - 1) * 0.5f * AlignFactor();
        for (int i = 0; i < verts.Count; i++)
        {
            var v = verts[i];
            v.position.x += shift0 + spacing * (i / 6);
            verts[i] = v;
        }

        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        foreach (var v in verts)
        {
            minX = Mathf.Min(minX, v.position.x); maxX = Mathf.Max(maxX, v.position.x);
            minY = Mathf.Min(minY, v.position.y); maxY = Mathf.Max(maxY, v.position.y);
        }
        for (int i = 0; i < verts.Count; i++)
        {
            var v = verts[i];
            float ty = Mathf.InverseLerp(minY, maxY, v.position.y);
            // metallic: bright top, a darker band just below the middle, cooler bottom
            Color c = Color.Lerp(bottom, top, Mathf.SmoothStep(0f, 1f, ty));
            c *= 1f - 0.18f * Mathf.Exp(-Mathf.Pow((ty - 0.42f) / 0.08f, 2f));
            if (shinePos > -0.5f)
            {
                float tx = Mathf.InverseLerp(minX, maxX, v.position.x) + (ty - 0.5f) * 0.15f;   // slanted sweep
                float s = Mathf.Exp(-Mathf.Pow((tx - shinePos) / shineWidth, 2f));
                c = Color.Lerp(c, shine, s * 0.85f);
            }
            Color32 orig = v.color;
            v.color = new Color(c.r, c.g, c.b, orig.a / 255f);
            verts[i] = v;
        }
        vh.Clear();
        vh.AddUIVertexTriangleStream(verts);
    }

    float AlignFactor()
    {
        var t = (Text)graphic;
        switch (t.alignment)
        {
            case TextAnchor.UpperLeft: case TextAnchor.MiddleLeft: case TextAnchor.LowerLeft: return 0f;
            case TextAnchor.UpperRight: case TextAnchor.MiddleRight: case TextAnchor.LowerRight: return 2f;
            default: return 1f;
        }
    }
}
