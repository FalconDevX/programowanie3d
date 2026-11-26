using UnityEngine;

// Particle effects created from code: explosions, hit sparks, space dust that conveys speed.
public class Effects : MonoBehaviour
{
    public static Effects I { get; private set; }

    public Material particleMaterial;   // Lab6/Glow with the Spark texture
    public Material debrisMaterial;     // rock material (asteroid debris)
    public Mesh debrisMesh;

    ParticleSystem fire, sparks, debris, smoke;

    void Awake()
    {
        I = this;
        fire = CreateSystem("Fire", 400, true);
        sparks = CreateSystem("Sparks", 600, true);
        smoke = CreateSystem("Smoke", 300, true);
        debris = CreateSystem("Debris", 300, false);

        var r = sparks.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.06f;
        r.lengthScale = 1.5f;

        var d = debris.GetComponent<ParticleSystemRenderer>();
        d.renderMode = ParticleSystemRenderMode.Mesh;
        d.mesh = debrisMesh;
        d.material = debrisMaterial;
        d.alignment = ParticleSystemRenderSpace.Local;
        var rot = debris.rotationOverLifetime;
        rot.enabled = true;
        rot.separateAxes = true;
        rot.x = new ParticleSystem.MinMaxCurve(-4f, 4f);
        rot.y = new ParticleSystem.MinMaxCurve(-4f, 4f);
        rot.z = new ParticleSystem.MinMaxCurve(-4f, 4f);
        var dm = debris.main;
        dm.startRotation3D = true;
        dm.startRotationX = new ParticleSystem.MinMaxCurve(0, 6.28f);
        dm.startRotationY = new ParticleSystem.MinMaxCurve(0, 6.28f);
        dm.startRotationZ = new ParticleSystem.MinMaxCurve(0, 6.28f);
        var ds = debris.sizeOverLifetime;
        ds.enabled = true;
        ds.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0.7f, 1f, 1f, 0f));

        // fire colours: white -> yellow -> orange -> red -> nothing
        var col = fire.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(new Color(1f, 1f, 0.9f), 0f), new GradientColorKey(new Color(1f, 0.75f, 0.3f), 0.15f),
                    new GradientColorKey(new Color(1f, 0.35f, 0.1f), 0.5f), new GradientColorKey(new Color(0.5f, 0.08f, 0.05f), 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.4f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var fs = fire.sizeOverLifetime;
        fs.enabled = true;
        fs.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.4f, 1f, 1f));

        var sc = sparks.colorOverLifetime;
        sc.enabled = true;
        var gs = new Gradient();
        gs.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.9f, 0.6f), 0f), new GradientColorKey(new Color(1f, 0.4f, 0.1f), 1f) },
                   new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        sc.color = gs;

        var smc = smoke.colorOverLifetime;
        smc.enabled = true;
        var gd = new Gradient();
        gd.SetKeys(new[] { new GradientColorKey(new Color(0.35f, 0.3f, 0.3f), 0f), new GradientColorKey(new Color(0.1f, 0.1f, 0.12f), 1f) },
                   new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.25f, 0.2f), new GradientAlphaKey(0f, 1f) });
        smc.color = gd;
        var sms = smoke.sizeOverLifetime;
        sms.enabled = true;
        sms.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.5f, 1f, 1.4f));
    }

    ParticleSystem CreateSystem(string name, int max, bool glow)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var m = ps.main;
        m.loop = true;                 // the system keeps "playing", particles are added with Emit()
        m.playOnAwake = true;
        m.maxParticles = max;
        m.simulationSpace = ParticleSystemSimulationSpace.World;
        m.startSpeed = 0f;
        var e = ps.emission;
        e.enabled = false;
        var sh = ps.shape;
        sh.enabled = false;
        var r = go.GetComponent<ParticleSystemRenderer>();
        if (glow) r.material = particleMaterial;
        ps.Play();
        return ps;
    }

    static void Emit(ParticleSystem ps, Vector3 pos, int count, Vector2 speed, Vector2 size, Vector2 life, Color color, Vector3 drift)
    {
        var p = new ParticleSystem.EmitParams { applyShapeToPosition = false };
        for (int i = 0; i < count; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            p.position = pos + dir * size.x * 0.3f;
            p.velocity = dir * Random.Range(speed.x, speed.y) + drift;
            p.startSize = Random.Range(size.x, size.y);
            p.startLifetime = Random.Range(life.x, life.y);
            p.startColor = color;
            p.rotation = Random.Range(0f, 360f);
            ps.Emit(p, 1);
        }
    }

    // Explosion of the given scale; drift = velocity of the object (e.g. an enemy) so the cloud keeps moving
    public static void Explosion(Vector3 pos, float scale, bool withDebris = true, Vector3 drift = default)
    {
        if (I == null) return;
        Emit(I.fire, pos, Mathf.RoundToInt(18 + 10 * scale), new Vector2(1.5f, 6f) * scale, new Vector2(1.2f, 3.2f) * scale,
             new Vector2(0.4f, 1.0f), Color.white, drift * 0.5f);
        Emit(I.sparks, pos, Mathf.RoundToInt(25 + 10 * scale), new Vector2(10f, 32f) * Mathf.Sqrt(scale), new Vector2(0.08f, 0.2f),
             new Vector2(0.3f, 0.9f), Color.white, drift * 0.5f);
        Emit(I.smoke, pos, Mathf.RoundToInt(6 + 4 * scale), new Vector2(0.5f, 2.5f) * scale, new Vector2(2f, 4f) * scale,
             new Vector2(1.2f, 2.4f), Color.white, drift * 0.3f);
        if (withDebris)
            Emit(I.debris, pos, Mathf.RoundToInt(6 + 5 * scale), new Vector2(3f, 12f) * Mathf.Sqrt(scale), new Vector2(0.15f, 0.5f) * scale,
                 new Vector2(1.2f, 2.5f), Color.white, drift * 0.5f);
    }

    // Big blue-white shockwave of a proton torpedo
    public static void TorpedoBlast(Vector3 pos, float radius)
    {
        if (I == null) return;
        Emit(I.fire, pos, 40, new Vector2(radius * 0.8f, radius * 1.6f), new Vector2(2f, 5f), new Vector2(0.3f, 0.7f),
             new Color(0.6f, 0.8f, 1f), Vector3.zero);
        Emit(I.sparks, pos, 90, new Vector2(30f, 70f), new Vector2(0.1f, 0.25f), new Vector2(0.4f, 0.9f), new Color(0.7f, 0.9f, 1f), Vector3.zero);
        Explosion(pos, 2.2f, false);
    }

    public static void HitSparks(Vector3 pos, Color color)
    {
        if (I == null) return;
        Emit(I.sparks, pos, 10, new Vector2(6f, 18f), new Vector2(0.06f, 0.14f), new Vector2(0.15f, 0.4f), color, Vector3.zero);
        Emit(I.fire, pos, 2, new Vector2(0.5f, 1f), new Vector2(0.6f, 1.0f), new Vector2(0.1f, 0.2f), color, Vector3.zero);
    }

    public static void PickupFlash(Vector3 pos, Color color)
    {
        if (I == null) return;
        Emit(I.sparks, pos, 24, new Vector2(4f, 14f), new Vector2(0.06f, 0.16f), new Vector2(0.3f, 0.6f), color, Vector3.zero);
    }

    // Hyperspace: long blue-white streaks rushing past the camera
    public static ParticleSystem HyperspaceStreaks(Transform camera)
    {
        if (I == null) return null;
        var go = new GameObject("Hyperspace Streaks");
        go.transform.SetParent(camera, false);
        go.transform.localPosition = new Vector3(0f, 0f, 220f);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var m = ps.main;
        m.loop = true;
        m.startLifetime = 0.9f;
        m.startSpeed = 0f;
        m.startSize = new ParticleSystem.MinMaxCurve(0.15f, 0.35f);
        m.startColor = new ParticleSystem.MinMaxGradient(new Color(0.7f, 0.85f, 1f), new Color(1f, 1f, 1f));
        m.maxParticles = 3000;
        m.simulationSpace = ParticleSystemSimulationSpace.Local;
        var v = ps.velocityOverLifetime;
        v.enabled = true;
        v.space = ParticleSystemSimulationSpace.Local;
        v.z = new ParticleSystem.MinMaxCurve(-260f, -420f);
        v.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        v.y = new ParticleSystem.MinMaxCurve(0f, 0f);
        var e = ps.emission;
        e.rateOverTime = new ParticleSystem.MinMaxCurve(1200f);
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Circle;
        sh.radius = 60f;
        sh.radiusThickness = 0.85f;     // keep the very centre clear
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.3f), new GradientAlphaKey(1f, 1f) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.material = I.particleMaterial;
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.12f;
        r.lengthScale = 2f;
        ps.Play();
        return ps;
    }

    // Space dust attached to the camera - streaks that show the speed
    public static ParticleSystem SpaceDust(Transform camera, Material mat)
    {
        var go = new GameObject("Space Dust");
        go.transform.SetParent(camera, false);
        go.transform.localPosition = new Vector3(0f, 0f, 90f);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var m = ps.main;
        m.loop = true;
        m.startLifetime = 3.5f;
        m.startSpeed = 0f;
        m.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.12f);
        m.startColor = new Color(0.75f, 0.8f, 1f, 0.6f);
        m.maxParticles = 3000;
        m.simulationSpace = ParticleSystemSimulationSpace.World;
        var e = ps.emission;
        e.rateOverTime = 0f;
        e.rateOverDistance = 7f;
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Box;
        sh.scale = new Vector3(90f, 55f, 20f);
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 1f) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.material = mat;
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.cameraVelocityScale = 0.06f;
        r.velocityScale = 0f;
        r.lengthScale = 1f;
        ps.Play();
        return ps;
    }
}
