using UnityEngine;

// Particle effects created from code: explosions, hit sparks, space dust that conveys speed.
public class Effects : MonoBehaviour
{
    public static Effects I { get; private set; }

    public Material particleMaterial;   // Lab6/Glow with the Spark texture
    public Material debrisMaterial;     // rock material (asteroid debris)
    public Mesh debrisMesh;

    ParticleSystem fire, sparks, debris, smoke, flash, shockwave, embers, dust;
    ParticleSystem flipFire, flipSmoke;   // rendered flipbook explosions (null if the materials are missing)
    Material fireMat, flashMat, ringMat;

    // short-lived point lights that light up nearby asteroids and ships during a blast
    struct Burst { public Light light; public float t, life, peak; }
    readonly Burst[] lights = new Burst[6];
    int nextLight;
    ChaseCamera chase;

    void Awake() => Init();

    // (re)creates everything - also called lazily if a hot script reload wiped the runtime fields
    void Init()
    {
        I = this;
        // HDR copies of the glow material - values above 1 drive the Bloom post-process
        fireMat = Boosted(particleMaterial, 2.2f);
        flashMat = Boosted(particleMaterial, 9f);
        ringMat = Boosted(particleMaterial, 3.5f);
        ringMat.mainTexture = RingTexture();

        fire = CreateSystem("Fire", 900, true);
        sparks = CreateSystem("Sparks", 1200, true);
        smoke = CreateSystem("Smoke", 500, true);
        debris = CreateSystem("Debris", 1500, false);
        flash = CreateSystem("Flash", 60, true);
        shockwave = CreateSystem("Shockwave", 40, true);
        embers = CreateSystem("Embers", 800, true);
        // sun-lit, alpha-blended rock dust (Resources/Lab6_Dust, made by RealismSetup); additive fallback
        var dustMat = Resources.Load<Material>("Lab6_Dust");
        dust = CreateSystem("Dust", 2500, dustMat == null);
        if (dustMat != null) dust.GetComponent<ParticleSystemRenderer>().material = dustMat;
        var dc = dust.colorOverLifetime;
        dc.enabled = true;
        var gdust = new Gradient();
        gdust.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.92f, 0.06f), new GradientAlphaKey(0.7f, 0.55f), new GradientAlphaKey(0f, 1f) });
        dc.color = gdust;
        var dsz = dust.sizeOverLifetime;
        dsz.enabled = true;
        dsz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.35f, 4f, 4f), new Keyframe(0.3f, 0.85f), new Keyframe(1f, 1.4f)));
        var drot = dust.rotationOverLifetime;
        drot.enabled = true;
        drot.z = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);
        var dlim = dust.limitVelocityOverLifetime;
        dlim.enabled = true;
        dlim.limit = 0.5f;
        dlim.dampen = 0.03f;

        flipFire = FlipbookSystem("Flipbook Fireball", Resources.Load<Material>("Lab6_ExplosionFlip"), 1.25f);
        flipSmoke = FlipbookSystem("Flipbook Smoke", Resources.Load<Material>("Lab6_SmokeFlip"), 1.5f);

        fire.GetComponent<ParticleSystemRenderer>().material = fireMat;
        flash.GetComponent<ParticleSystemRenderer>().material = flashMat;
        shockwave.GetComponent<ParticleSystemRenderer>().material = ringMat;
        shockwave.GetComponent<ParticleSystemRenderer>().maxParticleSize = 4f;   // the torpedo's wave may fill the whole view

        // flash: blinding core that fades almost instantly
        var flc = flash.colorOverLifetime;
        flc.enabled = true;
        var gf = new Gradient();
        gf.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.7f, 0.35f), 1f) },
                   new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        flc.color = gf;
        var fls = flash.sizeOverLifetime;
        fls.enabled = true;
        fls.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 1.3f));

        // shockwave: a ring that races outwards and thins out
        var swc = shockwave.colorOverLifetime;
        swc.enabled = true;
        var gw = new Gradient();
        gw.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                   new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.6f, 0.35f), new GradientAlphaKey(0f, 1f) });
        swc.color = gw;
        var sws = shockwave.sizeOverLifetime;
        sws.enabled = true;
        var ring = new AnimationCurve(new Keyframe(0f, 0.05f, 6f, 6f), new Keyframe(0.35f, 0.75f, 1f, 1f), new Keyframe(1f, 1f, 0.2f, 0f));
        sws.size = new ParticleSystem.MinMaxCurve(1f, ring);

        // embers: hot fragments that keep glowing and slowly drift away
        var er = embers.GetComponent<ParticleSystemRenderer>();
        er.renderMode = ParticleSystemRenderMode.Stretch;
        er.velocityScale = 0.12f;
        er.lengthScale = 1f;
        // no drag in space: embers fly straight out and burn out (they used to slow down and hover around)
        var ec = embers.colorOverLifetime;
        ec.enabled = true;
        var ge = new Gradient();
        ge.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.95f, 0.7f), 0f), new GradientColorKey(new Color(1f, 0.5f, 0.15f), 0.4f),
                           new GradientColorKey(new Color(0.7f, 0.12f, 0.04f), 1f) },
                   new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.6f), new GradientAlphaKey(0f, 1f) });
        ec.color = ge;

        for (int i = 0; i < lights.Length; i++)
        {
            var lgo = new GameObject("Blast Light " + i);
            lgo.transform.SetParent(transform, false);
            var l = Lab6Render.AddLight(lgo, LightType.Point);
            l.shadows = LightShadows.None;
            l.enabled = false;
            lights[i].light = l;
        }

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
        rot.x = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);   // slow tumble (rad/s) - they used to spin like crazy
        rot.y = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
        rot.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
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
                   new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.4f, 0.15f), new GradientAlphaKey(0f, 1f) });
        smc.color = gd;
        var sms = smoke.sizeOverLifetime;
        sms.enabled = true;
        sms.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.5f, 1f, 2.2f));
    }

    static Material Boosted(Material src, float intensity)
    {
        var m = new Material(src);
        Color c = src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white;
        m.SetColor("_Color", new Color(c.r * intensity, c.g * intensity, c.b * intensity, c.a));
        return m;
    }

    static Texture2D RingTexture()
    {
        const int n = 128;
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float r = new Vector2(x - n / 2f + 0.5f, y - n / 2f + 0.5f).magnitude / (n / 2f);
                float ringA = Mathf.Exp(-Mathf.Pow((r - 0.82f) / 0.07f, 2f));        // sharp bright edge
                float inner = Mathf.Clamp01(1f - r / 0.82f) * 0.12f;                   // faint heat haze inside
                px[y * n + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(ringA + inner) * (r < 1f ? 1f : 0f));
            }
        t.SetPixels(px);
        t.Apply();
        return t;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        for (int i = 0; i < lights.Length; i++)
        {
            if (lights[i].light == null || !lights[i].light.enabled) continue;
            lights[i].t += dt;
            float k = lights[i].t / lights[i].life;
            if (k >= 1f) { lights[i].light.enabled = false; continue; }
            lights[i].light.intensity = lights[i].peak * (1f - k) * (1f - k);
        }
    }

    void FlashLight(Vector3 pos, float range, float intensity, Color color, float life)
    {
        ref var b = ref lights[nextLight];
        nextLight = (nextLight + 1) % lights.Length;
        b.light.transform.position = pos;
        b.light.range = range;
        b.light.color = color;
        b.light.intensity = Lab6Render.Lux(intensity);
        b.light.enabled = true;
        b.t = 0f;
        b.life = life;
        b.peak = Lab6Render.Lux(intensity);
    }

    // the closer the blast, the harder the camera shakes
    void ShakeFrom(Vector3 pos, float strength)
    {
        if (chase == null && Camera.main != null) chase = Camera.main.GetComponent<ChaseCamera>();
        if (chase == null) return;
        float d = (chase.transform.position - pos).magnitude;
        float s = strength / (1f + d / 18f);
        if (s > 0.08f) chase.Shake(Mathf.Min(s, 2.2f));
    }

    static void EmitFixed(ParticleSystem ps, Vector3 pos, float size, float life, Color color, Vector3 velocity)
    {
        var p = new ParticleSystem.EmitParams { applyShapeToPosition = false, position = pos, velocity = velocity,
                                                startSize = size, startLifetime = life, startColor = color,
                                                rotation = Random.Range(0f, 360f) };
        ps.Emit(p, 1);
    }

    System.Collections.IEnumerator Aftershocks(Vector3 pos, float scale, Vector3 drift)
    {
        int n = scale > 1.5f ? 4 : (scale > 1f ? 3 : 2);
        float t0 = 0f;
        for (int i = 0; i < n; i++)
        {
            float wait = Random.Range(0.06f, 0.16f);
            yield return new WaitForSeconds(wait);
            t0 += wait;
            Vector3 p = pos + drift * t0 + Random.insideUnitSphere * scale * 1.6f;
            float s = scale * Random.Range(0.35f, 0.6f);
            EmitFixed(flash, p, 4f * s, 0.1f, Color.white, drift);
            EmitFlip(flipFire, p, 1, new Vector2(4f, 6f) * s, new Vector2(1f, 1.4f), Color.white, drift, s);
            Emit(fire, p, Mathf.RoundToInt(10 + 6 * s), new Vector2(1f, 4f) * s, new Vector2(1f, 2.6f) * s,
                 new Vector2(0.3f, 0.7f), Color.white, drift * 0.6f);
            Emit(sparks, p, 12, new Vector2(8f, 24f), new Vector2(0.06f, 0.15f), new Vector2(0.2f, 0.6f), Color.white, drift * 0.5f);
            FlashLight(p, 10f * s + 6f, 4f * s, new Color(1f, 0.6f, 0.3f), 0.25f);
        }
    }

    // 5x5 flipbook played once over each particle's lifetime; grows a little and fades out at the very end
    ParticleSystem FlipbookSystem(string name, Material mat, float grow)
    {
        if (mat == null) return null;
        var ps = CreateSystem(name, 120, false);
        ps.GetComponent<ParticleSystemRenderer>().material = mat;
        var tsa = ps.textureSheetAnimation;
        tsa.enabled = true;
        tsa.numTilesX = 5;
        tsa.numTilesY = 5;
        tsa.animation = ParticleSystemAnimationType.WholeSheet;
        tsa.frameOverTime = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0f, 1f, 1f));
        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.75f, 2f, 2f), new Keyframe(1f, grow)));
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.z = new ParticleSystem.MinMaxCurve(-0.35f, 0.35f);
        return ps;
    }

    static void EmitFlip(ParticleSystem ps, Vector3 pos, int count, Vector2 size, Vector2 life, Color color, Vector3 drift, float spread)
    {
        if (ps == null) return;
        for (int i = 0; i < count; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            var p = new ParticleSystem.EmitParams
            {
                applyShapeToPosition = false,
                position = pos + dir * spread * Random.value,
                velocity = drift + dir * spread * Random.Range(0.3f, 1.2f),
                startSize = Random.Range(size.x, size.y),
                startLifetime = Random.Range(life.x, life.y),
                startColor = color,
                rotation = Random.Range(0f, 360f),
            };
            ps.Emit(p, 1);
        }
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

    // Explosion of the given scale; drift = velocity of the object (e.g. an enemy) so the cloud keeps moving.
    // Layers: blinding flash + light, expanding shockwave ring, fireball, sparks, glowing embers, smoke,
    // rock debris and a few delayed secondary blasts.
    static bool Ready()
    {
        if (I == null) return false;
        if (I.fire == null || I.dust == null) I.Init();   // fields are lost on a hot script reload
        return true;
    }

    // Shattered asteroid: rock doesn't burn in vacuum - a brief impact flash, sparks, glowing grit and an
    // expanding cloud of sun-lit dust; the big chunks themselves are real objects (see Fragment).
    public static void RockBurst(Vector3 pos, float scale)
    {
        if (!Ready()) return;
        EmitFixed(I.flash, pos, 3.5f * scale, 0.09f, new Color(1f, 0.9f, 0.75f), Vector3.zero);
        I.FlashLight(pos, 12f * scale + 8f, 3.5f * scale, new Color(1f, 0.85f, 0.65f), 0.3f);
        Emit(I.sparks, pos, Mathf.RoundToInt(20 + 14 * scale), new Vector2(10f, 34f) * Mathf.Sqrt(scale), new Vector2(0.06f, 0.16f),
             new Vector2(0.25f, 0.8f), Color.white, Vector3.zero);
        Emit(I.embers, pos, Mathf.RoundToInt(6 + 5 * scale), new Vector2(12f, 30f) * Mathf.Sqrt(scale), new Vector2(0.08f, 0.18f),
             new Vector2(0.4f, 0.9f), Color.white, Vector3.zero);
        if (I.flipSmoke != null)
            EmitFlip(I.flipSmoke, pos, 2 + Mathf.RoundToInt(scale * 0.6f), new Vector2(4f, 6.5f) * scale, new Vector2(1.6f, 2.4f),
                     new Color(0.62f, 0.58f, 0.54f), Vector3.zero, scale * 1.2f);
        Emit(I.dust, pos, Mathf.RoundToInt(6 + 4 * scale), new Vector2(3f, 9f) * Mathf.Sqrt(scale), new Vector2(2f, 4.5f) * scale,
             new Vector2(1.4f, 2.8f), new Color(0.55f, 0.52f, 0.49f), Vector3.zero);
        Emit(I.debris, pos, Mathf.RoundToInt(14 + 8 * scale), new Vector2(14f, 36f) * Mathf.Sqrt(scale), new Vector2(0.08f, 0.3f) * scale,
             new Vector2(0.8f, 1.6f), Color.white, Vector3.zero);
        I.ShakeFrom(pos, 0.5f * scale);
    }

    // A broken rock leaves a big, slowly spreading cloud of sun-lit dust that hangs in space for several seconds
    // before it thins out, plus a spray of fine grit (r = the rock's radius).
    public static void RockDust(Vector3 pos, float r)
    {
        if (!Ready()) return;
        float s = Mathf.Clamp(r, 0.8f, 14f);
        float amount = Mathf.Pow(s, 1.4f);   // a big rock leaves far more rubble than a small one
        Color c = new Color(0.6f, 0.56f, 0.52f);
        // inner dense core + outer wide veil (thick, hardly see-through at first)
        Emit(I.dust, pos, Mathf.RoundToInt(12 + 7 * amount), new Vector2(0.5f, 2.5f) * Mathf.Sqrt(s), new Vector2(1.2f, 2.4f) * s,
             new Vector2(5f, 9f), c, Vector3.zero);
        Emit(I.dust, pos, Mathf.RoundToInt(6 + 3 * amount), new Vector2(2f, 5f) * Mathf.Sqrt(s), new Vector2(2.2f, 3.8f) * s,
             new Vector2(6f, 11f), c * 0.9f, Vector3.zero);
        // rubble: lots of small grit flung out, scaled with the rock
        Emit(I.debris, pos, Mathf.RoundToInt(40 + 22 * amount), new Vector2(3f, 15f) * Mathf.Sqrt(s), new Vector2(0.05f, 0.2f) * Mathf.Sqrt(s),
             new Vector2(3f, 6f), Color.white, Vector3.zero);
    }

    public static void Explosion(Vector3 pos, float scale, bool withDebris = true, Vector3 drift = default, bool ring = true)
    {
        if (!Ready()) return;
        Vector3 d = drift * 0.5f;

        EmitFixed(I.flash, pos, 7f * scale, 0.14f, Color.white, d);
        EmitFixed(I.flash, pos, 16f * scale, 0.22f, new Color(1f, 0.55f, 0.25f, 0.5f), d);
        if (ring) EmitFixed(I.shockwave, pos, 18f * scale, 0.55f, new Color(1f, 0.8f, 0.55f), d);
        I.FlashLight(pos, 22f * scale + 10f, 10f * scale, new Color(1f, 0.62f, 0.3f), 0.55f);

        // rendered fireball flipbook (fire -> smoke) as the main body, a few procedural flames for the hot core
        bool flip = I.flipFire != null;
        if (flip)
        {
            EmitFlip(I.flipFire, pos, 2 + Mathf.RoundToInt(scale), new Vector2(5f, 8f) * scale, new Vector2(1.3f, 1.8f), Color.white, d, scale * 1.3f);
            EmitFlip(I.flipSmoke, pos, 1 + Mathf.RoundToInt(scale * 0.5f), new Vector2(7f, 10f) * scale, new Vector2(2f, 2.8f),
                     new Color(0.25f, 0.23f, 0.22f), d * 0.8f, scale);
        }
        Emit(I.fire, pos, Mathf.RoundToInt((flip ? 8 : 26) + (flip ? 5 : 16) * scale), new Vector2(2f, 8f) * scale, new Vector2(1.3f, 3.4f) * scale,
             new Vector2(0.3f, 0.75f), Color.white, d);   // no oxygen - the fireball burns out fast
        Emit(I.sparks, pos, Mathf.RoundToInt(45 + 20 * scale), new Vector2(12f, 40f) * Mathf.Sqrt(scale), new Vector2(0.08f, 0.22f),
             new Vector2(0.3f, 1.0f), Color.white, d);
        Emit(I.embers, pos, Mathf.RoundToInt(20 + 12 * scale), new Vector2(10f, 28f) * Mathf.Sqrt(scale), new Vector2(0.1f, 0.25f),
             new Vector2(0.7f, 1.5f), Color.white, d);
        Emit(I.smoke, pos, Mathf.RoundToInt(4 + 3 * scale), new Vector2(0.5f, 3f) * scale, new Vector2(2.5f, 5f) * scale,
             new Vector2(1.2f, 2.4f), Color.white, drift * 0.3f);
        Emit(I.dust, pos, Mathf.RoundToInt(10 + 6 * scale), new Vector2(1f, 4.5f) * scale, new Vector2(2.5f, 5f) * scale,
             new Vector2(2.5f, 4.5f), new Color(0.16f, 0.15f, 0.14f), drift * 0.4f);   // dark soot
        if (withDebris)
            Emit(I.debris, pos, Mathf.RoundToInt(10 + 7 * scale), new Vector2(12f, 32f) * Mathf.Sqrt(scale), new Vector2(0.15f, 0.55f) * scale,
                 new Vector2(0.8f, 1.6f), Color.white, d);

        I.StartCoroutine(I.Aftershocks(pos, scale, d));
        I.ShakeFrom(pos, 0.9f * scale);
    }

    // Big blue-white shockwave of a proton torpedo
    public static void TorpedoBlast(Vector3 pos, float radius)
    {
        if (!Ready()) return;
        var blue = new Color(0.6f, 0.8f, 1f);
        EmitFixed(I.flash, pos, radius * 1.4f, 0.2f, Color.white, Vector3.zero);
        EmitFixed(I.flash, pos, radius * 3f, 0.35f, new Color(0.5f, 0.7f, 1f, 0.6f), Vector3.zero);
        // (the expanding shockwave sphere itself: FieldSpawner.Shockwave / Lab6/Shockwave)
        I.FlashLight(pos, radius * 5f, 22f, new Color(0.65f, 0.8f, 1f), 0.8f);
        Emit(I.fire, pos, 60, new Vector2(radius * 0.8f, radius * 1.6f), new Vector2(2f, 5f), new Vector2(0.3f, 0.8f), blue, Vector3.zero);
        Emit(I.sparks, pos, 140, new Vector2(30f, 80f), new Vector2(0.1f, 0.28f), new Vector2(0.4f, 1.1f), new Color(0.7f, 0.9f, 1f), Vector3.zero);
        Emit(I.embers, pos, 60, new Vector2(8f, 22f), new Vector2(0.12f, 0.3f), new Vector2(1.5f, 3.5f), new Color(0.75f, 0.9f, 1f), Vector3.zero);
        Explosion(pos, 2.2f, false, default, ring: false);   // (no second, orange ring)
    }

    // blaster muzzle flash: a short red-white burst at the cannon tip (one light per volley is enough)
    public static void MuzzleFlash(Vector3 pos, bool light)
    {
        if (!Ready()) return;
        EmitFixed(I.flash, pos, 1.6f, 0.06f, new Color(1f, 0.25f, 0.18f, 0.9f), Vector3.zero);
        if (light) I.FlashLight(pos, 18f, 5f, new Color(1f, 0.2f, 0.12f), 0.07f);
    }

    public static void HitSparks(Vector3 pos, Color color)
    {
        if (!Ready()) return;
        Emit(I.sparks, pos, 10, new Vector2(6f, 18f), new Vector2(0.06f, 0.14f), new Vector2(0.15f, 0.4f), color, Vector3.zero);
        Emit(I.fire, pos, 2, new Vector2(0.5f, 1f), new Vector2(0.6f, 1.0f), new Vector2(0.1f, 0.2f), color, Vector3.zero);
    }

    public static void PickupFlash(Vector3 pos, Color color)
    {
        if (!Ready()) return;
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

    // slowly tumbling sun-lit grains close to the ship (visible at any speed, glint towards the star)
    static void Motes(Transform camera)
    {
        var src = Resources.Load<Material>("Lab6_Dust");
        if (src == null) return;
        var go = new GameObject("Space Motes");
        go.transform.SetParent(camera, false);
        go.transform.localPosition = new Vector3(0f, 0f, 25f);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var m = ps.main;
        m.loop = true;
        m.simulationSpace = ParticleSystemSimulationSpace.World;
        m.startLifetime = new ParticleSystem.MinMaxCurve(5f, 9f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0.6f);
        m.startSize = new ParticleSystem.MinMaxCurve(0.15f, 0.6f);
        m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        m.startColor = new ParticleSystem.MinMaxGradient(new Color(0.8f, 0.8f, 0.8f, 0.35f), new Color(1f, 1f, 1f, 0.8f));
        m.maxParticles = 1500;
        var e = ps.emission;
        e.rateOverTime = 60f;
        e.rateOverDistance = 4f;
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Box;
        sh.scale = new Vector3(60f, 36f, 70f);
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(1f, 0.8f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.z = new ParticleSystem.MinMaxCurve(-1f, 1f);
        var r = go.GetComponent<ParticleSystemRenderer>();
        var mat = new Material(src) { name = "Motes" };
        mat.SetFloat("_FogAmount", 0.5f);
        mat.EnableKeyword("_FADING_ON");
        mat.SetVector("_CameraFadeParams", new Vector4(1.5f, 1f / 4f, 0f, 0f));
        r.material = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        ps.Play();
        ps.Simulate(8f, true, true);
        ps.Play();
    }

    // Space dust attached to the camera - streaks that show the speed
    public static ParticleSystem SpaceDust(Transform camera, Material mat)
    {
        var go = new GameObject("Space Dust");
        go.transform.SetParent(camera, false);
        go.transform.localPosition = new Vector3(0f, 0f, 55f);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var m = ps.main;
        m.loop = true;
        m.startLifetime = 4f;
        m.startSpeed = 0f;
        m.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.16f);
        m.startColor = new ParticleSystem.MinMaxGradient(new Color(0.75f, 0.82f, 1f, 0.55f), new Color(1f, 0.95f, 0.85f, 0.9f));
        m.maxParticles = 6000;
        m.simulationSpace = ParticleSystemSimulationSpace.World;
        var e = ps.emission;
        e.rateOverTime = 0f;
        e.rateOverTime = 120f;         // some dust is there even when you hover
        e.rateOverDistance = 16f;
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Box;
        sh.scale = new Vector3(80f, 50f, 110f);   // all around and ahead of the ship, not only in a wall far ahead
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
        ps.Simulate(4f, true, true);
        ps.Play();
        Motes(camera);
        return ps;
    }
}
