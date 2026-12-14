using System.Collections.Generic;
using UnityEngine;

// Collectible inside the flight tube: shield refill (+1 shield, +1 torpedo, +2 missiles) or blue crystal (+nitro, +points).
// Nitro crystals come in different shapes and sizes: each one picks a random procedural crystal mesh
// (single shards, double points, flat slabs, small clusters of spikes), a random size and tilt.
public class Pickup : MonoBehaviour
{
    public bool shield;
    public float radius = 1.6f;
    float phase, spin;
    Vector3 baseScale;
    Vector3 axis = Vector3.up;

    static readonly List<Mesh> variants = new List<Mesh>();

    void Start()
    {
        phase = Random.value * 6f;
        spin = Random.Range(40f, 120f) * (Random.value < 0.5f ? -1f : 1f);
        if (!shield) Randomise();
        baseScale = transform.localScale;
    }

    void Randomise()
    {
        if (variants.Count == 0)
            for (int i = 0; i < 10; i++) variants.Add(MakeCrystal(i));
        var part = transform.Find("Crystal");
        var mf = part != null ? part.GetComponent<MeshFilter>() : null;
        if (mf != null) mf.sharedMesh = variants[Random.Range(0, variants.Count)];
        transform.localScale *= Random.Range(0.75f, 1.45f);
        transform.rotation = Random.rotation;
        axis = Random.onUnitSphere;
        var halo = transform.Find("Halo");
        if (halo != null) halo.localScale *= Random.Range(0.8f, 1.1f);
    }

    void Update()
    {
        transform.Rotate(shield ? Vector3.up : axis, spin * Time.deltaTime, Space.World);
        transform.localScale = baseScale * (1f + 0.1f * Mathf.Sin(Time.time * 4f + phase));
    }

    // ---- procedural crystal shapes (built once, shared by all pickups)

    static Mesh MakeCrystal(int kind)
    {
        var rng = new System.Random(kind * 977 + 13);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        var v = new List<Vector3>();
        var t = new List<int>();

        // one prism: n-sided body between two cut rings, pointed top (and optionally bottom)
        void Shard(Vector3 basePos, Vector3 dir, float width, float length, int sides, bool doublePoint, float flat)
        {
            Quaternion q = Quaternion.FromToRotation(Vector3.up, dir.normalized);
            float tw = R(0f, Mathf.PI);
            Vector3 P(float a, float y, float w) =>
                basePos + q * new Vector3(Mathf.Cos(a + tw) * w, y, Mathf.Sin(a + tw) * w * flat);
            float y0 = doublePoint ? -length * 0.25f : 0f, y1 = length * 0.6f;
            Vector3 tip = basePos + q * new Vector3(R(-0.1f, 0.1f) * width, length, 0f);
            Vector3 bottom = basePos + q * new Vector3(0f, doublePoint ? -length * 0.6f : 0f, 0f);
            var ring0 = new Vector3[sides];
            var ring1 = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides + R(-0.15f, 0.15f);
                float w = width * R(0.85f, 1.1f);
                ring0[i] = P(a, y0, w);
                ring1[i] = P(a, y1, w * R(0.85f, 1f));
            }
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                Quad(ring0[i], ring1[i], ring1[j], ring0[j]);
                Tri(ring1[i], tip, ring1[j]);
                Tri(ring0[j], bottom, ring0[i]);
            }
        }
        void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            // flat-shaded: own vertices per face
            int s = v.Count;
            v.Add(a); v.Add(b); v.Add(c);
            t.Add(s); t.Add(s + 1); t.Add(s + 2);
        }
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Tri(a, b, c); Tri(a, c, d); }

        switch (kind % 5)
        {
            case 0:   // classic double-pointed gem
                Shard(Vector3.zero, Vector3.up, R(0.45f, 0.6f), R(1.1f, 1.5f), 6, true, 1f);
                break;
            case 1:   // long thin needle
                Shard(new Vector3(0f, -0.9f, 0f), Vector3.up, R(0.25f, 0.35f), R(2f, 2.6f), (int)R(4f, 6.99f), false, 1f);
                break;
            case 2:   // flat slab
                Shard(Vector3.zero, Vector3.up, R(0.6f, 0.8f), R(0.9f, 1.2f), (int)R(5f, 7.99f), true, R(0.3f, 0.45f));
                break;
            case 3:   // small cluster of spikes from one base
            {
                int n = (int)R(3f, 5.99f);
                for (int i = 0; i < n; i++)
                {
                    Vector3 dir = Vector3.up + new Vector3(R(-0.8f, 0.8f), 0f, R(-0.8f, 0.8f));
                    Shard(new Vector3(R(-0.2f, 0.2f), -0.6f, R(-0.2f, 0.2f)), dir, R(0.18f, 0.3f), R(0.9f, 1.8f), (int)R(4f, 6.99f), false, 1f);
                }
                break;
            }
            default:  // chunky twin crystal
                Shard(new Vector3(-0.15f, -0.3f, 0f), new Vector3(-0.3f, 1f, 0f), R(0.35f, 0.45f), R(1.2f, 1.6f), 6, true, 1f);
                Shard(new Vector3(0.2f, -0.2f, 0.1f), new Vector3(0.4f, 1f, 0.2f), R(0.3f, 0.4f), R(0.9f, 1.3f), 6, true, 1f);
                break;
        }

        var m = new Mesh { name = "Crystal Variant " + kind };
        m.SetVertices(v);
        m.SetTriangles(t, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }
}
