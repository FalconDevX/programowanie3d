using UnityEngine;

// The X-wing's four fusial engines: each nozzle face glows white-hot in the centre and pink-orange towards the rim,
// with a soft halo around it and a short, faint exhaust plume. Brightness follows the throttle (idle / W / brake),
// the afterburner (nitro) makes the cores whiter and the plumes longer, and there is a subtle flicker.
// A warm point light behind the ship lights the wings from the engines (HIGH / ULTRA).
public class EngineFX : MonoBehaviour
{
    public Renderer[] cores, halos, plumes;   // plumes: optional quads under a pivot at the nozzle (stretched)
    public ParticleSystem[] exhaust;          // irregular flame: soft puffs out of each nozzle
    public Light engineLight;
    public Color coreColor = new Color(5f, 3.9f, 4.4f);    // white-hot with a pink tint
    public Color haloColor = new Color(1.9f, 0.42f, 0.95f); // pink-magenta glow around the nozzle
    public Color plumeColor = new Color(0.9f, 0.32f, 0.2f);

    PlayerShip ship;
    MaterialPropertyBlock mpb;
    Vector3[] plumeScale;
    float level = 1f;
    float lastSpeed = -1f, accel, thrust = 1f;   // smoothed acceleration (m/s^2) and the flame size it drives
    TrailRenderer[] streaks;                     // (unused - no streaks)
    Vector3[] haloScale;

    void Start()
    {
        ship = GetComponentInParent<PlayerShip>();
        mpb = new MaterialPropertyBlock();
        plumeScale = new Vector3[plumes != null ? plumes.Length : 0];
        for (int i = 0; i < plumeScale.Length; i++) plumeScale[i] = plumes[i].transform.parent.localScale;
        Settings.Changed += Refresh;
        Refresh();
        // film look: no flame, no streaks - just glowing nozzles (override what the prefab stored)
        coreColor = new Color(5f, 3.9f, 4.4f);
        haloColor = new Color(1.9f, 0.42f, 0.95f);
        if (exhaust != null)
            foreach (var ps in exhaust)
                if (ps != null) { ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); ps.gameObject.SetActive(false); }
        exhaust = null;
        if (engineLight != null) engineLight.color = new Color(1f, 0.45f, 0.75f);
        if (plumes != null) foreach (var p in plumes) if (p != null) p.enabled = false;
        if (halos != null)
        {
            haloScale = new Vector3[halos.Length];
            for (int i = 0; i < halos.Length; i++) if (halos[i] != null) haloScale[i] = halos[i].transform.localScale;
        }
        // a thin, long fading streak behind every nozzle (world space - it stays where the ship has been)
        if (exhaust != null)
        {
            streaks = new TrailRenderer[exhaust.Length];
            var mat = exhaust.Length > 0 && exhaust[0] != null ? exhaust[0].GetComponent<ParticleSystemRenderer>().sharedMaterial : null;
            for (int i = 0; i < exhaust.Length; i++)
            {
                if (exhaust[i] == null) continue;
                var go = new GameObject("Streak");
                go.transform.SetParent(exhaust[i].transform, false);
                var tr = go.AddComponent<TrailRenderer>();
                tr.sharedMaterial = mat;
                tr.time = 0.4f;
                tr.minVertexDistance = 0.4f;
                tr.widthMultiplier = 0.35f;
                tr.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.25f, 0.6f), new Keyframe(1f, 0f));
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.85f, 0.75f), 0f), new GradientColorKey(new Color(1f, 0.45f, 0.3f), 0.3f), new GradientColorKey(new Color(0.7f, 0.2f, 0.15f), 1f) },
                          new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.4f, 0.35f), new GradientAlphaKey(0f, 1f) });
                tr.colorGradient = g;
                tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                tr.receiveShadows = false;
                tr.numCapVertices = 2;
                streaks[i] = tr;
                var main = exhaust[i].main;
                main.maxParticles = 600;   // longer-lived puffs need room
            }
        }
    }

    void OnDestroy() => Settings.Changed -= Refresh;

    void Refresh()
    {
        if (engineLight != null) engineLight.enabled = Settings.Quality >= 2;
    }

    void LateUpdate()
    {
        float target = 1f;
        bool boost = false;
        if (ship != null)
        {
            if (ship.IsDestroyed) target = 0f;
            else
            {
                float k = ship.speed / Mathf.Max(1f, ship.baseSpeed);   // ~0.5 braking, 1 cruise, >1 throttle / nitro
                boost = ship.Boosting;
                target = Mathf.Clamp(0.45f + 0.55f * k, 0.35f, 1.3f) + (boost ? 0.5f : 0f);
            }
        }
        level = Mathf.Lerp(level, target, 1f - Mathf.Exp(-6f * Time.deltaTime));
        // acceleration: speeding up (W / nitro) blows a big long flame, braking chokes it to a short one
        float dt = Mathf.Max(1e-4f, Time.deltaTime);
        if (ship != null)
        {
            if (lastSpeed < 0f) lastSpeed = ship.speed;
            float a = (ship.speed - lastSpeed) / dt;
            lastSpeed = ship.speed;
            accel = Mathf.Lerp(accel, a, 1f - Mathf.Exp(-5f * dt));
        }
        float accelK = Mathf.Clamp(accel / Mathf.Max(1f, ship != null ? ship.baseSpeed : 40f), -1f, 2f);   // ~ +1 hard throttle, +2 nitro kick, -1 braking
        float wantThrust = level <= 0.01f ? 0f : Mathf.Clamp(level * (1f + 0.6f * accelK), 0.3f, 3f);
        thrust = Mathf.Lerp(thrust, wantThrust, 1f - Mathf.Exp(-8f * dt));
        float t = Time.time;

        for (int i = 0; i < cores.Length; i++)
        {
            float flick = 1f + 0.06f * Mathf.Sin(t * 37f + i * 1.7f) + 0.04f * Mathf.Sin(t * 23f + i);
            Set(cores[i], Color.Lerp(coreColor, new Color(6f, 5f, 5.5f), boost ? 0.5f : 0f) * (0.55f + 0.45f * level) * flick);
            if (halos != null && i < halos.Length)
            {
                float power = Mathf.Lerp(0.8f, 1.25f, Mathf.InverseLerp(0.3f, 2.6f, thrust));   // slightly stronger when accelerating
                Set(halos[i], haloColor * level * power * flick);
                if (haloScale != null && halos[i] != null) halos[i].transform.localScale = haloScale[i] * Mathf.Lerp(0.92f, 1.12f, Mathf.InverseLerp(0.3f, 2.6f, thrust));
            }
        }
        float stretch = Mathf.Lerp(0.6f, 2.2f, Mathf.InverseLerp(0.4f, 1.8f, level));
        for (int i = 0; i < plumeScale.Length; i++)
        {
            Set(plumes[i], plumeColor * level * (1f + 0.08f * Mathf.Sin(t * 29f + i)));
            var s = plumeScale[i];
            plumes[i].transform.parent.localScale = new Vector3(s.x, s.y * stretch, s.z);
        }
        if (exhaust != null)
            foreach (var ps in exhaust)
            {
                if (ps == null) continue;
                var main = ps.main;
                float k = Mathf.InverseLerp(0.3f, 2.6f, thrust);
                main.startSpeedMultiplier = Mathf.Lerp(0.4f, 1.3f, k);      // the flame reaches a bit further back...
                main.startLifetimeMultiplier = Mathf.Lerp(0.55f, 0.9f, k);  // short-lived puffs: a short flame
                main.startSizeMultiplier = Mathf.Lerp(0.7f, 1.45f, k);      // ...and swells under acceleration
                var em = ps.emission;
                em.rateOverTimeMultiplier = level <= 0.01f ? 0f : 220f * Mathf.Clamp(thrust, 0.5f, 1.3f);
            }
        if (streaks != null)
        {
            float k = Mathf.InverseLerp(0.3f, 2.6f, thrust);
            foreach (var tr in streaks)
            {
                if (tr == null) continue;
                tr.emitting = level > 0.01f;
                tr.time = Mathf.Lerp(0.015f, 0.05f, k);   // very short streaks (a few metres)
                tr.widthMultiplier = Mathf.Lerp(0.15f, 0.35f, k) * (exhaust.Length > 0 ? exhaust[0].transform.lossyScale.x : 1f);
            }
        }
        if (engineLight != null) engineLight.intensity = Lab6Render.Lux(1.6f * level * Mathf.Lerp(0.8f, 1.4f, Mathf.InverseLerp(0.3f, 2.6f, thrust)));
    }

    void Set(Renderer r, Color c)
    {
        if (r == null) return;
        mpb.SetColor("_Color", c);
        r.SetPropertyBlock(mpb);
    }
}
