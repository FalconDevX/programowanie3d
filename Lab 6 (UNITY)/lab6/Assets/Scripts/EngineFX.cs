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
    public Color coreColor = new Color(5f, 2.6f, 2.1f);
    public Color haloColor = new Color(1.6f, 0.55f, 0.32f);
    public Color plumeColor = new Color(0.9f, 0.32f, 0.2f);

    PlayerShip ship;
    MaterialPropertyBlock mpb;
    Vector3[] plumeScale;
    float level = 1f;

    void Start()
    {
        ship = GetComponentInParent<PlayerShip>();
        mpb = new MaterialPropertyBlock();
        plumeScale = new Vector3[plumes != null ? plumes.Length : 0];
        for (int i = 0; i < plumeScale.Length; i++) plumeScale[i] = plumes[i].transform.parent.localScale;
        Settings.Changed += Refresh;
        Refresh();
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
        float t = Time.time;

        for (int i = 0; i < cores.Length; i++)
        {
            float flick = 1f + 0.06f * Mathf.Sin(t * 37f + i * 1.7f) + 0.04f * Mathf.Sin(t * 23f + i);
            Set(cores[i], Color.Lerp(coreColor, new Color(6f, 5f, 5.5f), boost ? 0.5f : 0f) * (0.55f + 0.45f * level) * flick);
            if (halos != null && i < halos.Length) Set(halos[i], haloColor * level * flick);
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
                main.startSpeedMultiplier = Mathf.Lerp(0.5f, 2.4f, Mathf.InverseLerp(0.4f, 1.8f, level));   // longer flame on throttle / nitro
                var em = ps.emission;
                em.rateOverTimeMultiplier = level <= 0.01f ? 0f : 220f * Mathf.Clamp(level, 0.5f, 1.6f);
            }
        if (engineLight != null) engineLight.intensity = 1.6f * level;
    }

    void Set(Renderer r, Color c)
    {
        if (r == null) return;
        mpb.SetColor("_Color", c);
        r.SetPropertyBlock(mpb);
    }
}
