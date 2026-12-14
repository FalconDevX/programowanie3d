using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Turns a background planet into a world torn apart (level "SHATTERED WORLD"): the side facing the ship is
// broken open - a white-gold molten core glows through the hole, huge chunks of crust hang in front of it and
// drift away, a stream of rubble trails off towards the sun and glowing embers spray out of the crater.
// Everything lives in the planet's local space (body radius 450), so it follows the planet around the camera.
public class ShatteredPlanet : MonoBehaviour
{
    const float R = 450f;

    struct Chunk { public Transform t; public Vector3 v, spin; }
    readonly List<Chunk> chunks = new List<Chunk>();
    readonly List<Transform> billboards = new List<Transform>();
    Transform cam;

    public static ShatteredPlanet Create(Transform planet, GameObject[] rockPrefabs, Material glow, Transform cam, Vector3 sunDir)
    {
        var s = planet.gameObject.AddComponent<ShatteredPlanet>();
        s.cam = cam;
        s.Build(rockPrefabs, glow, sunDir);
        return s;
    }

    void Build(GameObject[] rockPrefabs, Material glow, Vector3 sunDir)
    {
        var rng = new System.Random(4242);
        float Rnd() => (float)rng.NextDouble();
        Vector3 InSphere() { Vector3 p; do p = new Vector3(Rnd() * 2 - 1, Rnd() * 2 - 1, Rnd() * 2 - 1); while (p.sqrMagnitude > 1f); return p; }

        // dark, scorched crust; no clouds; a thin hot-golden atmosphere
        var mpb = new MaterialPropertyBlock();
        var body = transform.Find("Body");
        if (body != null)
        {
            var r = body.GetComponent<Renderer>();
            r.GetPropertyBlock(mpb);
            mpb.SetColor("_BaseColor", new Color(0.36f, 0.31f, 0.27f));
            r.SetPropertyBlock(mpb);
        }
        var clouds = transform.Find("Clouds");
        if (clouds != null) clouds.gameObject.SetActive(false);
        var atmo = transform.Find("Atmosphere");
        if (atmo != null)
        {
            var r = atmo.GetComponent<Renderer>();
            mpb.Clear();
            r.GetPropertyBlock(mpb);
            mpb.SetColor("_Color", new Color(0.45f, 0.26f, 0.1f));
            r.SetPropertyBlock(mpb);
        }

        // the crater faces the ship, turned a little towards the sun
        Vector3 toCam = -transform.localPosition.normalized;
        if (cam != null) toCam = (cam.position - transform.position).normalized;
        Vector3 d = (toCam + sunDir.normalized * 0.35f).normalized;
        Vector3 side = Vector3.Cross(d, Vector3.up).normalized;
        Vector3 up = Vector3.Cross(side, d);
        Vector3 crater = d * R;
        // rubble streams off towards the sun
        Vector3 stream = (sunDir.normalized - d * Vector3.Dot(sunDir.normalized, d)).normalized;

        if (glow != null)
        {
            var coreTex = CoreTexture();
            // the molten core seen through the hole, its halo, and a wide warm bloom around the crater
            Billboard("Core", glow, coreTex, crater * 1.03f, R * 0.95f, new Color(6f, 3.6f, 1.5f));
            Billboard("Core Heat", glow, coreTex, crater * 1.04f, R * 1.5f, new Color(0.9f, 0.42f, 0.14f));
            Billboard("Core Bloom", glow, coreTex, crater * 1.05f, R * 3.2f, new Color(0.16f, 0.09f, 0.035f));
        }

        // hot light from the core: lights the inner faces of the chunks
        var light = Lab6Render.AddLight(new GameObject("Core Light"), LightType.Point);
        light.transform.SetParent(transform, false);
        light.transform.localPosition = crater * 1.12f;
        light.color = new Color(1f, 0.62f, 0.28f);
        light.range = R * 2.4f * transform.lossyScale.x;
        light.intensity = Lab6Render.Lux(9f);
        light.shadows = LightShadows.None;

        // chunks of crust: a dense cluster right over the crater, thinning out, plus a long trail towards the sun
        if (rockPrefabs != null && rockPrefabs.Length > 0)
        {
            for (int i = 0; i < 70; i++)
            {
                bool trail = i >= 42;
                Vector3 p;
                float size;
                if (!trail)
                {
                    float out_ = Mathf.Lerp(1.0f, 1.75f, Rnd() * Rnd());
                    float spread = R * Mathf.Lerp(0.15f, 0.75f, (out_ - 1f) / 0.75f);
                    var o = InSphere();
                    p = crater * out_ + (side * o.x + up * o.y) * spread + d * o.z * R * 0.08f;
                    size = R * Mathf.Lerp(0.05f, 0.16f, Rnd()) * Mathf.Lerp(1f, 0.5f, (out_ - 1f) / 0.75f);
                }
                else
                {
                    float t = Rnd();
                    var o = InSphere();
                    p = crater * 1.1f + stream * (R * Mathf.Lerp(0.4f, 3.2f, t)) + d * (R * 0.35f * t) + o * R * Mathf.Lerp(0.12f, 0.45f, t);
                    size = R * Mathf.Lerp(0.07f, 0.02f, t) * Mathf.Lerp(0.6f, 1.2f, Rnd());
                }
                var src = rockPrefabs[rng.Next(rockPrefabs.Length)];
                // far-away chunks: the medium-detail mesh is plenty
                var lodT = src.transform.Find("LOD1");
                var mf = lodT != null ? lodT.GetComponent<MeshFilter>() : src.GetComponentInChildren<MeshFilter>();
                var mr = lodT != null ? lodT.GetComponent<MeshRenderer>() : src.GetComponentInChildren<MeshRenderer>();
                if (mf == null || mr == null) continue;
                var go = new GameObject("Chunk");
                go.transform.SetParent(transform, false);
                var child = new GameObject("Mesh");
                child.transform.SetParent(go.transform, false);
                child.transform.localPosition = mf.transform.localPosition;
                child.transform.localScale = mf.transform.localScale;
                child.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                var rr = child.AddComponent<MeshRenderer>();
                rr.sharedMaterials = mr.sharedMaterials;
                // chunks close over the molten core glow red-hot on their cracked faces (3 heat tiers)
                float heat = trail ? 0f : Mathf.Clamp01(1f - ((p.magnitude / R) - 1f) / 0.5f) * Mathf.Lerp(0.6f, 1f, Rnd());
                // (no red-hot glowing chunks)
                rr.shadowCastingMode = ShadowCastingMode.Off;
                go.transform.localPosition = p;
                go.transform.localRotation = Quaternion.Euler(Rnd() * 360f, Rnd() * 360f, Rnd() * 360f);
                go.transform.localScale = new Vector3(Mathf.Lerp(0.7f, 1.3f, Rnd()), Mathf.Lerp(0.6f, 1f, Rnd()), 1f) * size;
                Vector3 away = (p - crater * 0.8f).normalized;
                chunks.Add(new Chunk
                {
                    t = go.transform,
                    v = (away + (trail ? stream : Vector3.zero)).normalized * R * Mathf.Lerp(0.002f, 0.008f, Rnd()),
                    spin = new Vector3(Rnd() - 0.5f, Rnd() - 0.5f, Rnd() - 0.5f) * 12f,
                });
            }
        }

        // (no fire effects: the embers, lava globs and drifting sparks looked bad - just smoke and dust)
        CraterSmoke(crater, d, stream);
    }

    readonly Dictionary<(Material, int), Material> hot = new Dictionary<(Material, int), Material>();

    Material HotMaterial(Material src, float heat)
    {
        int tier = heat > 0.75f ? 2 : heat > 0.45f ? 1 : 0;
        var key = (src, tier);
        if (hot.TryGetValue(key, out var m)) return m;
        m = new Material(src) { name = src.name + " Hot" + tier };
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        // the albedo map doubles as the emission pattern: cracks and crevices glow, plates stay dark (HDRP Lit)
        if (src.HasProperty("_BaseColorMap") && m.HasProperty("_EmissiveColorMap"))
        {
            m.SetTexture("_EmissiveColorMap", src.GetTexture("_BaseColorMap"));
            m.EnableKeyword("_EMISSIVE_COLOR_MAP");
        }
        Color e = tier == 2 ? new Color(2.6f, 0.9f, 0.25f) : tier == 1 ? new Color(1.4f, 0.4f, 0.1f) : new Color(0.6f, 0.15f, 0.04f);
        m.SetColor("_EmissiveColor", e);
        hot[key] = m;
        return m;
    }

    void Billboard(string name, Material glow, Texture2D tex, Vector3 localPos, float size, Color color)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(transform, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = Vector3.one * size;
        var r = go.GetComponent<MeshRenderer>();
        var m = new Material(glow) { name = name };
        m.mainTexture = tex;
        m.SetColor("_Color", color);
        if (m.HasProperty("_Fresnel")) m.SetFloat("_Fresnel", 0f);
        r.sharedMaterial = m;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        billboards.Add(go.transform);
    }

    // white-hot centre, lumpy molten edge
    static Texture2D CoreTexture()
    {
        const int S = 256;
        var tex = new Texture2D(S, S, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[S * S];
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float u = x / (S - 1f) * 2f - 1f, w = y / (S - 1f) * 2f - 1f;
                float r = Mathf.Sqrt(u * u + w * w), a = Mathf.Atan2(w, u);
                float lump = 1f + 0.18f * Mathf.Sin(a * 5f + 1.3f) + 0.1f * Mathf.Sin(a * 11f + 0.4f) + 0.06f * Mathf.Sin(a * 23f);
                float rr = r / lump;
                float c = Mathf.Exp(-rr * rr * 14f) * 1.2f + Mathf.Exp(-rr * rr * 3.5f) * 0.35f;
                c *= Mathf.Clamp01((1f - r) * 3f);
                px[y * S + x] = new Color(c, c * 0.92f, c * 0.8f, 1f);
            }
        tex.SetPixels(px);
        tex.Apply(true);
        return tex;
    }

    static Material Boost(Material glow, float k, string name)
    {
        var m = new Material(glow) { name = name };
        Color c = glow.HasProperty("_Color") ? glow.GetColor("_Color") : Color.white;
        m.SetColor("_Color", new Color(c.r * k, c.g * k, c.b * k, c.a));
        if (m.HasProperty("_Fresnel")) m.SetFloat("_Fresnel", 0f);
        return m;
    }

    // a fountain of molten sparks out of the crater: streaked by their motion, flickering, cooling from
    // white-yellow through orange to a dull red as they fly off (and slowly pulled along the rubble stream)
    void Embers(Material glow, Vector3 crater, Vector3 d, Vector3 stream)
    {
        var go = new GameObject("Embers");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = crater * 1.02f;
        go.transform.localRotation = Quaternion.LookRotation(d + stream * 0.4f);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.startLifetime = new ParticleSystem.MinMaxCurve(10f, 26f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(R * 0.015f, R * 0.09f);
        main.startSize = new ParticleSystem.MinMaxCurve(R * 0.003f, R * 0.012f);
        main.startColor = Color.white;
        main.maxParticles = 4000;
        main.prewarm = true;
        main.loop = true;
        var em = ps.emission;
        em.rateOverTime = 180f;
        // bursts: the core spits every few seconds
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 80, 140, 0, 3.5f) });
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Cone;
        sh.angle = 38f;
        sh.radius = R * 0.32f;
        var force = ps.forceOverLifetime;   // drawn along the rubble stream
        force.enabled = true;
        force.space = ParticleSystemSimulationSpace.Local;
        Vector3 f = Quaternion.Inverse(go.transform.localRotation) * stream * R * 0.004f;
        force.x = f.x; force.y = f.y; force.z = f.z;
        var drag = ps.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.limit = R * 0.2f;
        drag.dampen = 0.02f;
        var noise = ps.noise;   // turbulent, flickering paths
        noise.enabled = true;
        noise.strength = R * 0.01f;
        noise.frequency = 0.6f;
        noise.scrollSpeed = 0.3f;
        noise.sizeAmount = 0.4f;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.97f, 0.8f), 0f), new GradientColorKey(new Color(1f, 0.72f, 0.28f), 0.15f),
                          new GradientColorKey(new Color(1f, 0.36f, 0.08f), 0.5f), new GradientColorKey(new Color(0.45f, 0.06f, 0.02f), 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.85f, 0.5f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.35f)));
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch;   // motion streaks
        r.velocityScale = 0.35f;
        r.lengthScale = 1.2f;
        r.material = Boost(glow, 3f, "Embers");
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.minParticleSize = 0.0008f;   // stay a visible spark far away
        r.maxParticleSize = 0.08f;
        ps.Play();
    }

    // big slow globs of lava hanging over the crater, glowing and fading
    void LavaBlobs(Material glow, Vector3 crater, Vector3 d, Vector3 stream)
    {
        var go = new GameObject("Lava Blobs");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = crater * 1.03f;
        go.transform.localRotation = Quaternion.LookRotation(d);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.startLifetime = new ParticleSystem.MinMaxCurve(14f, 24f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(R * 0.006f, R * 0.025f);
        main.startSize = new ParticleSystem.MinMaxCurve(R * 0.02f, R * 0.06f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.6f, 0.2f), new Color(1f, 0.4f, 0.1f));
        main.maxParticles = 300;
        main.prewarm = true;
        var em = ps.emission;
        em.rateOverTime = 12f;
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Cone;
        sh.angle = 45f;
        sh.radius = R * 0.25f;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.85f, 0.5f), 0f), new GradientColorKey(new Color(0.9f, 0.3f, 0.06f), 0.6f), new GradientColorKey(new Color(0.3f, 0.04f, 0.01f), 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.9f, 0.1f), new GradientAlphaKey(0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.material = Boost(glow, 2f, "Lava Blobs");
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.maxParticleSize = 0.15f;
        ps.Play();
    }

    // thick dark smoke and dust boiling out of the crater, lit orange from below by the core
    void CraterSmoke(Vector3 crater, Vector3 d, Vector3 stream)
    {
        var src = Resources.Load<Material>("Lab6_Dust");
        if (src == null) return;
        var go = new GameObject("Crater Smoke");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = crater * 1.05f;
        go.transform.localRotation = Quaternion.LookRotation(d + stream * 0.6f);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.startLifetime = new ParticleSystem.MinMaxCurve(30f, 50f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(R * 0.004f, R * 0.012f);
        main.startSize = new ParticleSystem.MinMaxCurve(R * 0.25f, R * 0.6f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.35f, 0.24f, 0.17f, 0.5f), new Color(0.22f, 0.16f, 0.12f, 0.35f));
        main.maxParticles = 220;
        main.prewarm = true;
        var em = ps.emission;
        em.rateOverTime = 5f;
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Cone;
        sh.angle = 30f;
        sh.radius = R * 0.35f;
        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(1f, 2.2f)));
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        // starts glowing orange (lit by the core), cools to brown-grey smoke
        g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.55f, 0.25f), 0f), new GradientColorKey(new Color(0.6f, 0.45f, 0.35f), 0.25f), new GradientColorKey(new Color(0.45f, 0.4f, 0.36f), 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.1f), new GradientAlphaKey(0.7f, 0.6f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.z = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
        var r = go.GetComponent<ParticleSystemRenderer>();
        var m = new Material(src) { name = "Crater Smoke" };
        m.DisableKeyword("_SOFTPARTICLES_ON");
        m.DisableKeyword("_FADING_ON");
        r.material = m;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.maxParticleSize = 1f;
        r.sortingFudge = -20f;   // in front of the core glow
        ps.Play();
    }

    // around the ship: glowing embers and grey ash drifting through the field (the world is burning nearby)
    void LocalEmbers(Material glow)
    {
        if (cam == null) return;
        var go = new GameObject("Drifting Embers");
        var follow = go.AddComponent<FollowCamera>();
        follow.cam = cam;
        follow.ahead = 60f;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(5f, 10f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.3f);
        main.startColor = Color.white;
        main.maxParticles = 1500;
        var em = ps.emission;
        em.rateOverTime = 160f;
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Box;
        sh.scale = new Vector3(160f, 100f, 140f);
        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 1.2f;
        noise.frequency = 0.25f;
        noise.scrollSpeed = 0.4f;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.75f, 0.35f), 0f), new GradientColorKey(new Color(1f, 0.38f, 0.1f), 0.5f), new GradientColorKey(new Color(0.5f, 0.08f, 0.03f), 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.material = Boost(glow, 2.5f, "Drifting Embers");
        r.shadowCastingMode = ShadowCastingMode.Off;
        ps.Play();
        ps.Simulate(8f, true, true);
        ps.Play();
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        for (int i = 0; i < chunks.Count; i++)
        {
            var c = chunks[i];
            if (c.t == null) continue;
            c.t.localPosition += c.v * dt;
            c.t.Rotate(c.spin * dt, Space.Self);
        }
        if (cam != null)
            foreach (var b in billboards)
                b.rotation = Quaternion.LookRotation(b.position - cam.position, cam.up);
    }
}

// keeps an effect volume centred a little ahead of the camera
public class FollowCamera : MonoBehaviour
{
    public Transform cam;
    public float ahead = 50f;
    void LateUpdate()
    {
        if (cam == null) return;
        transform.position = cam.position + cam.forward * ahead;
        transform.rotation = cam.rotation;
    }
}
