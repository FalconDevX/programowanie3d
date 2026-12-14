using System.Collections.Generic;
using UnityEngine;

// Imperial fleet in the background of a level (LevelDefinition.destroyers): huge destroyers cruising slowly
// alongside the route, well outside the asteroid field and above it, so they tower over the rocks. Each has
// big blue engine glows, hundreds of small lit windows on its hull and blinking red/white running lights.
// Pure scenery - no collisions.
public class CapitalShips : MonoBehaviour
{
    class Ship
    {
        public Transform t;
        public Vector3 velocity;
        public ParticleSystem blink;
        public ParticleSystem.Particle[] blinkParts;
        public float phase;
    }
    readonly List<Ship> ships = new List<Ship>();

    public static CapitalShips Create(float routeLength, Material glow)
    {
        var prefab = Resources.Load<GameObject>("Lab6_StarDestroyer");
        if (prefab == null) { Debug.LogWarning("[Lab6] Star Destroyer prefab missing (rebuild scenes)"); return null; }
        var cs = new GameObject("Imperial Fleet").AddComponent<CapitalShips>();
        // side x, height y, start z (fraction of the route), length (m)
        var plan = new[]
        {
            new Vector4(-1500f, 330f, 0.45f, 2400f),
            new Vector4(1650f, 240f, 0.8f, 2200f),
            new Vector4(-1250f, -300f, 1.15f, 1700f),
        };
        for (int i = 0; i < plan.Length; i++)
        {
            var p = plan[i];
            var go = Instantiate(prefab, cs.transform);
            go.name = "Star Destroyer " + (i + 1);
            // the imported model sits upside down: roll its parts 180 deg about the length axis
            var flip = Quaternion.Euler(0f, 0f, 180f);
            foreach (Transform part in go.transform)
            {
                part.localPosition = flip * part.localPosition;
                part.localRotation = flip * part.localRotation;
            }
            var t = go.transform;
            t.position = new Vector3(p.x, p.y, p.z * routeLength);
            float yaw = p.x < 0f ? 5f : -6f;
            t.rotation = Quaternion.Euler(i == 2 ? 3f : -2f, yaw, i == 1 ? 3f : -2f);
            t.localScale = Vector3.one * p.w;
            var s = new Ship { t = t, velocity = t.forward * (i == 2 ? 16f : 11f), phase = i * 0.37f };
            if (glow != null)
            {
                Engines(t, glow);
                Windows(go, glow, i);
                s.blink = RunningLights(go, glow, out s.blinkParts);
            }
            cs.ships.Add(s);
        }
        return cs;
    }

    // three big blue engine glows at the stern, camera-facing
    static void Engines(Transform ship, Material glow)
    {
        var m = new Material(glow) { name = "SD Engine" };
        m.SetColor("_Color", new Color(0.6f, 0.85f, 3.2f, 1f));
        if (m.HasProperty("_Fresnel")) m.SetFloat("_Fresnel", 0f);
        float[] xs = { -0.075f, 0f, 0.075f };
        for (int i = 0; i < xs.Length; i++)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(q.GetComponent<Collider>());
            q.name = "Engine";
            q.transform.SetParent(ship, false);
            q.transform.localPosition = new Vector3(xs[i], -0.06f, -0.5f);
            q.transform.localScale = Vector3.one * (i == 1 ? 0.11f : 0.08f);
            var r = q.GetComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            q.AddComponent<FaceCamera>().offset = 0f;
        }
    }

    // The hull mesh (low LOD, readable) in the ship's local space - points on its surface for the lights.
    static Mesh HullMesh(GameObject ship, out Matrix4x4 toShip)
    {
        toShip = Matrix4x4.identity;
        foreach (var mf in ship.GetComponentsInChildren<MeshFilter>())
        {
            var m = mf.sharedMesh;
            if (m == null || !m.isReadable) continue;
            toShip = ship.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            return m;
        }
        return null;
    }

    static ParticleSystem StaticLights(GameObject ship, string name, Material glow, int max)
    {
        var go = new GameObject(name);
        go.transform.SetParent(ship.transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = max;
        main.playOnAwake = false;
        main.startLifetime = 1e6f;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        var em = ps.emission; em.enabled = false;
        var sh = ps.shape; sh.enabled = false;
        var r = go.GetComponent<ParticleSystemRenderer>();
        // particle colours are 8-bit - the HDR boost (for bloom) comes from the material
        var m = new Material(glow) { name = name };
        Color c = glow.HasProperty("_Color") ? glow.GetColor("_Color") : Color.white;
        m.SetColor("_Color", new Color(c.r * 3f, c.g * 3f, c.b * 3f, c.a));
        r.material = m;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.minParticleSize = 0.0012f;   // never smaller than ~1 px - the lights stay visible far away
        r.maxParticleSize = 0.05f;
        return ps;
    }

    // hundreds of small warm windows, mostly on the upper hull and the bridge tower (deterministic per ship)
    static void Windows(GameObject ship, Material glow, int seed)
    {
        var mesh = HullMesh(ship, out var toShip);
        if (mesh == null) return;
        var v = mesh.vertices;
        var n = mesh.normals;
        var rng = new System.Random(1234 + seed);
        var parts = new List<ParticleSystem.Particle>();
        for (int k = 0; k < 6000 && parts.Count < 700; k++)
        {
            int i = rng.Next(v.Length);
            Vector3 p = toShip.MultiplyPoint3x4(v[i]);
            Vector3 nn = n.Length > i ? toShip.MultiplyVector(n[i]).normalized : Vector3.up;
            if (nn.y < -0.2f && rng.NextDouble() < 0.8) continue;   // fewer underneath
            float warm = (float)rng.NextDouble();
            parts.Add(new ParticleSystem.Particle
            {
                position = p + nn * 0.0015f,
                startSize = 0.0018f + 0.0022f * (float)rng.NextDouble(),
                startColor = Color.Lerp(new Color(1f, 0.86f, 0.62f), new Color(0.75f, 0.9f, 1f), warm < 0.75f ? 0f : 1f) * 1.6f,
                remainingLifetime = 1e6f,
                startLifetime = 1e6f,
            });
        }
        var ps = StaticLights(ship, "Windows", glow, parts.Count);
        ps.SetParticles(parts.ToArray(), parts.Count);
        ps.Play();
        ps.Pause();   // frozen in place: no simulation cost
    }

    // a few bigger red / white beacons that blink (at the tips, the tower, along the edges)
    static ParticleSystem RunningLights(GameObject ship, Material glow, out ParticleSystem.Particle[] parts)
    {
        var mesh = HullMesh(ship, out var toShip);
        parts = null;
        if (mesh == null) return null;
        var b = mesh.bounds;
        var v = mesh.vertices;
        // extremes of the hull in ship space: nose, two stern corners, tower top, keel
        Vector3 nose = Vector3.zero, top = Vector3.zero, left = Vector3.zero, right = Vector3.zero, bottom = Vector3.zero;
        float zMax = float.MinValue, yMax = float.MinValue, xMin = float.MaxValue, xMax = float.MinValue, yMin = float.MaxValue;
        for (int i = 0; i < v.Length; i += 3)
        {
            Vector3 p = toShip.MultiplyPoint3x4(v[i]);
            if (p.z > zMax) { zMax = p.z; nose = p; }
            if (p.y > yMax) { yMax = p.y; top = p; }
            if (p.x < xMin) { xMin = p.x; left = p; }
            if (p.x > xMax) { xMax = p.x; right = p; }
            if (p.y < yMin) { yMin = p.y; bottom = p; }
        }
        var spots = new[] { nose, top, left, right, bottom, Vector3.Lerp(nose, left, 0.5f), Vector3.Lerp(nose, right, 0.5f) };
        parts = new ParticleSystem.Particle[spots.Length];
        for (int i = 0; i < spots.Length; i++)
            parts[i] = new ParticleSystem.Particle
            {
                position = spots[i],
                startSize = 0.008f,
                startColor = i == 1 ? new Color(3f, 3f, 3f) : new Color(3f, 0.25f, 0.15f),
                remainingLifetime = 1e6f,
                startLifetime = 1e6f,
            };
        var ps = StaticLights(ship, "Running Lights", glow, parts.Length);
        ps.SetParticles(parts, parts.Length);
        ps.Play();
        ps.Pause();
        return ps;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        foreach (var s in ships)
        {
            if (s.t == null) continue;
            s.t.position += s.velocity * dt;
            if (s.blink == null) continue;
            // red ones blink together (1 s cycle, short flash), the white tower light double-flashes
            float c = Mathf.Repeat(Time.time + s.phase, 1.4f);
            for (int i = 0; i < s.blinkParts.Length; i++)
            {
                bool on = i == 1 ? (c < 0.1f || (c > 0.25f && c < 0.35f)) : c > 0.7f && c < 0.95f;
                Color baseCol = i == 1 ? new Color(3f, 3f, 3f) : new Color(3f, 0.25f, 0.15f);
                s.blinkParts[i].startColor = on ? baseCol : new Color(baseCol.r, baseCol.g, baseCol.b, 0.08f);
            }
            s.blink.SetParticles(s.blinkParts, s.blinkParts.Length);
        }
    }
}
