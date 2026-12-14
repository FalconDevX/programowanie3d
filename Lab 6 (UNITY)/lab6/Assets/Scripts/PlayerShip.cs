using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// Player's starfighter, arcade space-sim handling in the spirit of Battlefront-style starfighters:
// - the mouse pushes a virtual stick (the dot around the reticle): small moves = fine corrections,
//   a big push = a hard turn; the stick slowly re-centres by itself
// - W full throttle, S brake, Shift afterburner (limited, recharges); A / D roll
// - Q homing missile: keep an enemy near the reticle to lock on, then fire; lasers overheat if held too long
// - agility is best at low / mid speed and worst on the afterburner - brake to make tight turns
// - the velocity follows the nose with some grip, so hard turns drift a little (more on the afterburner)
// LMB / Space - lasers (slight assist towards the lead marker), RMB / F - proton torpedo.
public class PlayerShip : MonoBehaviour
{
    [Header("Model parts")]
    public Transform pivot;            // tilts when banking (the cockpit lives here too)
    public GameObject visual;          // external model (hidden in cockpit view)
    public Cockpit cockpit;
    public Transform[] cannons;
    public TrailRenderer[] trails;
    public GameObject laserPrefab;
    public GameObject torpedoPrefab;

    [Header("Flight")]
    public float speed = 30f;
    [HideInInspector] public float baseSpeed = 30f;   // cruise speed of the level
    public float throttleFactor = 1.4f;    // W
    public float boostFactor = 2.1f;       // Shift (afterburner)
    public float brakeFactor = 0.8f;       // S (the minimum speed: braking only eases off)
    public float pitchRate = 125f;          // deg/s at full stick deflection (cruise speed)
    public float yawRate = 105f;
    public float rollRate = 260f;
    public float stickRecentre = 1.3f;     // how fast the virtual stick drifts back to the centre
    public float aimDistance = 80f;        // distance of the aiming point shown by the crosshair
    public float assistAngle = 3f;         // lasers bend towards the lead marker when it is this close (degrees)
    public float maxTurnAngle = 45f;       // the nose never points further than this from the route (+Z)
    public float nitroBurnTime = 3.5f;     // seconds of Shift a full nitro bar lasts
    public float nitroPerCrystal = 0.12f;  // a chain of 5 crystals = 60 % of the bar

    public void AddNitro(float amount) => boostEnergy = Mathf.Min(1f, boostEnergy + amount);

    [Header("Weapons")]
    public float fireInterval = 0.07f;      // volley every 0.14 s (~7 per second)
    public float laserSpeed = 340f;
    public float laserLifetime = 1.4f;
    public float torpedoSpeed = 210f;
    public float torpedoInterval = 0.8f;
    public float torpedoBlastRadius = 14f;

    [HideInInspector] public bool controlsEnabled;
    [HideInInspector] public int shields = 3;
    [HideInInspector] public int torpedoes = 5;
    [HideInInspector] public int missiles = 6;
    public const int MaxShields = 3;
    public const int MaxTorpedoes = 5;
    public const int MaxMissiles = 6;

    [Header("Missiles / heat")]
    public float lockTime = 0.9f;          // seconds an enemy must stay near the reticle to lock
    public float lockAngle = 14f;
    public float heatPerVolley = 0.0115f;  // ~43 volleys (~6 s of continuous fire) to overheat
    public float coolRate = 0.5f;          // per second when not firing
    public EnemyFighter LockTarget { get; private set; }
    public float LockProgress { get; private set; }
    public bool Locked => LockTarget != null && LockProgress >= 1f;
    public float Heat { get; private set; }
    public bool Overheated { get; private set; }
    float missileCooldown;

    public float Z => transform.position.z;
    public Vector3 AimDirection { get; private set; } = Vector3.forward;
    public float Roll { get; private set; }
    public Quaternion AimRotation => heading;                 // the camera follows the ship's orientation
    public Quaternion Heading => heading;
    public bool AtBoundary { get; private set; }
    public Vector3 Velocity => velocity;
    public Vector2 Stick => stick;                             // virtual stick deflection, |stick| <= 1
    public float BoostEnergy => boostEnergy;
    public bool Boosting { get; private set; }
    public FieldSpawner field;

    Vector2 stick;
    Vector3 angVel;           // pitch, yaw, roll in deg/s (smoothed - rotation has a bit of inertia)
    Vector3 velocity;
    float bank, boostEnergy = 0.25f;   // a little nitro to start with
    Vector3 knock;   // push-back after bouncing off a big asteroid
    Quaternion heading = Quaternion.identity;
    float fireCooldown, torpedoCooldown;
    float invulnerableUntil;
    bool invulnerable, destroyed;
    AudioSource engine;

    struct Shot { public Transform t; public Vector3 v; public float life; public bool torpedo; public float age; public Vector3 dir; public bool lit; }
    const float TorpedoDrop = 0.35f;      // s of free fall after release before the motor lights
    const float TorpedoAccel = 260f;      // m/s^2 once lit - quick, but you see it pick up speed
    readonly List<Shot> shots = new List<Shot>();
    readonly Stack<Transform> laserPool = new Stack<Transform>();

    AudioLowPassFilter engineFilter;
    AudioSource cabin;          // engine drone heard inside the cockpit (Resources/Audio/CockpitAmbience, looped)
    bool inCockpit;

    void Awake()
    {
        engine = GetComponent<AudioSource>();
        if (engine != null)
        {
            engineFilter = gameObject.AddComponent<AudioLowPassFilter>();
            engineFilter.cutoffFrequency = 22000f;
        }
    }

    void Start()
    {
        if (engine != null) engine.Play();
        var clip = Resources.Load<AudioClip>("Audio/CockpitAmbience");
        if (clip != null)
        {
            cabin = gameObject.AddComponent<AudioSource>();
            cabin.clip = clip;
            cabin.loop = true;
            cabin.spatialBlend = 0f;
            cabin.playOnAwake = false;
            cabin.volume = 0f;
            cabin.time = Random.Range(0f, clip.length * 0.9f);
            cabin.Play();
        }
    }

    public void SetView(bool fromCockpit)
    {
        if (destroyed) return;
        visual.SetActive(!fromCockpit);
        if (cockpit != null) cockpit.gameObject.SetActive(fromCockpit);
        // in the cockpit the engine is a deep rumble through the hull
        if (engineFilter != null) engineFilter.cutoffFrequency = fromCockpit ? 700f : 22000f;
        inCockpit = fromCockpit;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        if (engine != null)
        {
            engine.volume = destroyed ? 0f : 0.35f * Settings.SfxVolume;
            if (cabin != null)
            {
                float cabinVol = destroyed || !inCockpit ? 0f : 0.55f * Settings.SfxVolume;
                cabin.volume = Mathf.MoveTowards(cabin.volume, cabinVol, Time.unscaledDeltaTime * 0.8f);
                cabin.pitch = 0.92f + speed / 400f + (Boosting ? 0.06f : 0f);
            }
            engine.pitch = 0.8f + speed / 100f + Mathf.Abs(angVel.y) * 0.002f + (Boosting ? 0.15f : 0f);
        }
        if (destroyed)
        {
            // the wreck keeps drifting and slowly loses speed
            transform.position += velocity * dt;
            velocity *= Mathf.Exp(-0.6f * dt);
            UpdateShots(dt);
            return;
        }

        var mouse = Mouse.current;
        var kb = Keyboard.current;

        // ---- virtual stick: mouse movement pushes it, it slowly re-centres
        if (controlsEnabled && mouse != null)
        {
            Vector2 d = mouse.delta.ReadValue() * (0.0032f * Settings.MouseSensitivity);
            if (Settings.InvertY) d.y = -d.y;
            stick += d;
            if (stick.sqrMagnitude > 1f) stick.Normalize();
        }
        stick = Vector2.Lerp(stick, Vector2.zero, 1f - Mathf.Exp(-stickRecentre * dt));
        // small deadzone + response curve: precise near the centre, full rate at the edge
        float mag = stick.magnitude;
        Vector2 s = mag < 0.04f ? Vector2.zero : stick / mag * Mathf.Pow((mag - 0.04f) / 0.96f, 1.5f);

        float roll = 0f;
        bool w = false, brake = false, shift = false;
        if (controlsEnabled && kb != null)
        {
            roll = (kb.aKey.isPressed ? 1f : 0f) - (kb.dKey.isPressed ? 1f : 0f);
            w = kb.wKey.isPressed;
            brake = kb.sKey.isPressed;
            shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
        }

        // ---- throttle and afterburner
        if (controlsEnabled)
        {
            // nitro: burns under Shift and does NOT recharge by itself - only crystals refill it
            Boosting = shift && boostEnergy > 0.005f;
            if (Boosting) boostEnergy = Mathf.Max(0f, boostEnergy - dt / nitroBurnTime);
            float target = baseSpeed * (Boosting ? boostFactor : w ? throttleFactor : brake ? brakeFactor : 1f);
            float accel = target > speed ? (Boosting ? 3.2f : 1.8f) : 2.6f;
            speed = Mathf.MoveTowards(speed, target, baseSpeed * accel * dt);
        }
        else Boosting = false;

        // ---- rotation: agility peaks at low / mid speed, the afterburner makes the ship sluggish
        float k = speed / Mathf.Max(1f, baseSpeed);
        float agility = Mathf.Clamp(1.45f - 0.5f * k, 0.5f, 1.25f);
        Vector3 targetAng = new Vector3(-s.y * pitchRate, s.x * yawRate, roll * rollRate) * agility;
        angVel = Vector3.Lerp(angVel, targetAng, 1f - Mathf.Exp(-7f * dt));
        heading = heading * Quaternion.Euler(angVel * dt);
        KeepInTunnelHeading(dt);

        // ---- velocity follows the nose with some grip (drifts in hard turns, more on the afterburner)
        Vector3 want = heading * Vector3.forward * speed;
        if (velocity.sqrMagnitude < 0.01f) velocity = want;
        velocity = Vector3.Lerp(velocity, want, 1f - Mathf.Exp(-(Boosting ? 1.6f : 3.4f) * dt));
        transform.position += (velocity + knock) * dt;
        knock = Vector3.Lerp(knock, Vector3.zero, 1f - Mathf.Exp(-3f * dt));
        KeepInTunnelPosition();   // no-op: free flight (the tube is switched off)
        // the edge of the asteroid field is an invisible, impassable wall - you slide along it
        if (field != null)
        {
            Vector3 wp = transform.position;
            if (field.ClampToWalls(ref wp, ref velocity)) { transform.position = wp; field.ClampToWalls(ref wp, ref knock); }
        }
        // free flight - but tell the pilot when they leave the asteroid field (the pre-built map) behind
        AtBoundary = field != null && field.OutsideMap(transform.position);

        // visual bank into yaw turns (on top of the real roll)
        bank = Mathf.Lerp(bank, -s.x * 28f * agility, 1f - Mathf.Exp(-5f * dt));
        pivot.localRotation = heading * Quaternion.Euler(0f, 0f, bank);
        Roll = Vector3.SignedAngle(Vector3.ProjectOnPlane(Vector3.up, pivot.forward), pivot.up, pivot.forward);

        // world-space firing direction (includes the ship's own velocity)
        AimDirection = (pivot.forward * laserSpeed + velocity).normalized;

        // ---- blinking after a hit
        if (invulnerable && Time.time > invulnerableUntil)
        {
            invulnerable = false;
            SetView(Settings.CockpitView);
        }
        if (invulnerable && !Settings.CockpitView)
            visual.SetActive(Mathf.Repeat(Time.time * 12f, 1f) > 0.35f);

        // ---- weapons
        fireCooldown -= dt;
        torpedoCooldown -= dt;
        bool fire = controlsEnabled && ((mouse != null && mouse.leftButton.isPressed) || (kb != null && kb.spaceKey.isPressed));
        bool torpedo = controlsEnabled && ((mouse != null && mouse.rightButton.wasPressedThisFrame) || (kb != null && kb.fKey.wasPressedThisFrame));
        // laser heat: rises with every volley, cools when idle; overheating locks the guns until 25 %
        if (Overheated && Heat <= 0.25f)
        {
            Overheated = false;
            if (SoundManager.I) SoundManager.Play(SoundManager.I.click, 0.6f, 1.4f);
        }
        if (fire && fireCooldown <= 0f && !Overheated)
        {
            fireCooldown = fireInterval * 2f;          // all four cannons per volley, so half as many volleys
            FireLasers();
            Heat = Mathf.Min(1f, Heat + heatPerVolley * 2f);
            if (Heat >= 1f)
            {
                Overheated = true;
                if (SoundManager.I) SoundManager.Play(SoundManager.I.hit, 0.45f, 1.6f);
            }
        }
        else if (!fire || Overheated)
            Heat = Mathf.Max(0f, Heat - coolRate * (Overheated ? 0.8f : 1f) * dt);

        // missile lock: the enemy nearest the reticle must stay there for lockTime
        var cand = controlsEnabled && field != null ? field.FindLockTarget(transform.position, pivot.forward, lockAngle, 650f) : null;
        if (cand != null && cand == LockTarget)
        {
            bool was = Locked;
            LockProgress = Mathf.Min(1f, LockProgress + dt / lockTime);
            if (!was && Locked && SoundManager.I) SoundManager.Play(SoundManager.I.hover, 0.8f, 1.7f);
        }
        else { LockTarget = cand; LockProgress = 0f; }
        missileCooldown -= dt;
        if (controlsEnabled && kb != null && kb.qKey.wasPressedThisFrame && missileCooldown <= 0f && missiles > 0)
            FireMissile();
        if (torpedo && torpedoCooldown <= 0f && torpedoes > 0)
        {
            torpedoCooldown = torpedoInterval;
            FireTorpedo();
        }
        UpdateShots(dt);
    }

    // ---- invisible tube along +Z: the nose can't swing further than maxTurnAngle from the route
    //      (so there is no turning back), and near the tube wall the nose is eased back towards the middle
    void KeepInTunnelHeading(float dt)
    {
        Vector3 f = heading * Vector3.forward;
        Vector3 target = f;

        float lim = field != null ? field.TunnelRadiusAt(transform.position.z) : FieldSpawner.TunnelRadius;
        Vector3 p = transform.position;
        float d = new Vector2(p.x, p.y).magnitude;
        float soft = lim * 0.7f;
        if (d > soft)
        {
            float over = Mathf.Clamp01((d - soft) / Mathf.Max(0.01f, lim - soft));
            Vector3 inward = new Vector3(-p.x, -p.y, 0f) / d;
            // only correct the part of the nose that points outwards
            float outward = Mathf.Max(0f, Vector3.Dot(f, -inward));
            target = (f + inward * (outward + 0.15f) * over).normalized;
            target = Vector3.RotateTowards(f, target, over * 70f * Mathf.Deg2Rad * dt, 0f);
        }

        if (field != null && !field.TunnelEnabled) return;
        if (Vector3.Angle(target, Vector3.forward) > maxTurnAngle)
            target = Vector3.RotateTowards(Vector3.forward, target, maxTurnAngle * Mathf.Deg2Rad, 0f);

        if (target != f)
        {
            heading = Quaternion.FromToRotation(f, target) * heading;   // keeps the roll
            // kill the part of the turn rate that pushes against the limit, so it feels like a soft stop
            angVel.x *= 0.85f;
            angVel.y *= 0.85f;
        }
    }

    // hard wall of the tube: never leave it, slide along it instead of bouncing
    void KeepInTunnelPosition()
    {
        float lim = field != null ? field.TunnelRadiusAt(transform.position.z) : FieldSpawner.TunnelRadius;
        Vector3 p = transform.position;
        Vector2 r = new Vector2(p.x, p.y);
        float d = r.magnitude;
        if (d <= lim) return;
        Vector2 n = r / d;
        transform.position = new Vector3(n.x * lim, n.y * lim, p.z);
        float vOut = velocity.x * n.x + velocity.y * n.y;
        if (vOut > 0f) { velocity.x -= n.x * vOut; velocity.y -= n.y * vOut; }
        float kOut = knock.x * n.x + knock.y * n.y;
        if (kOut > 0f) { knock.x -= n.x * kOut; knock.y -= n.y * kOut; }
    }

    void FireLasers()
    {
        // all four wing-tip cannons fire together, each bolt starting right at its own muzzle; the bolts
        // converge on whatever is under the crosshair (or 200 m ahead), so they hit what you aim at
        Vector3 aim = pivot.forward;
        float dist = field != null ? field.AimDistance(transform.position, aim, 200f) : 200f;
        Vector3 aimPoint = transform.position + aim * dist;
        for (int i = 0; i < cannons.Length; i++)
        {
            Transform t;
            if (laserPool.Count > 0) t = laserPool.Pop();
            else
            {
                t = Instantiate(laserPrefab).transform;
                if (i % 2 == 0) AddBoltLight(t.gameObject, new Color(1f, 0.18f, 0.12f));   // every other bolt lights up the rocks it passes
            }
            t.gameObject.SetActive(true);
            Vector3 v = LaserDirection(cannons[i].position, aimPoint) * laserSpeed + velocity;
            // the bolt mesh is centred on its pivot - push it forward by half its length so its tail sits in the muzzle
            t.SetPositionAndRotation(cannons[i].position + v.normalized * 1.9f, Quaternion.LookRotation(v));
            shots.Add(new Shot { t = t, v = v, life = laserLifetime });
        }
        for (int i = 0; i < cannons.Length; i++) Effects.MuzzleFlash(cannons[i].position, i == 0);
        if (SoundManager.I) SoundManager.Play(SoundManager.I.laser, 0.75f, Random.Range(0.95f, 1.08f));
    }

    // a small coloured point light travelling with a bolt: the bolt lights the rocks and the hull as it passes
    public static void AddBoltLight(GameObject bolt, Color color)
    {
        if (bolt.GetComponentInChildren<Light>(true) != null) return;
        var go = new GameObject("Bolt Light");
        go.transform.SetParent(bolt.transform, false);
        var l = Lab6Render.AddLight(go, LightType.Point);
        l.color = color;
        l.range = 14f;
        l.intensity = Lab6Render.Lux(6f);
        l.shadows = LightShadows.None;
    }

    // towards the aim point, or slightly bent towards an enemy's lead marker when the aim is already close to it
    Vector3 LaserDirection(Vector3 from, Vector3 aimPoint)
    {
        Vector3 dir = pivot.forward;
        Vector3 conv = (aimPoint - from).normalized;
        if (field != null && field.FindLead(transform.position, dir, velocity, laserSpeed, 25f, out Vector3 lead)
            && Vector3.Angle(dir, lead - transform.position) < assistAngle)
            return (lead - from).normalized;
        return conv;
    }

    void FireMissile()
    {
        missiles--;
        missileCooldown = 0.5f;
        var go = Instantiate(torpedoPrefab);
        go.transform.localScale *= 0.55f;
        go.transform.position = transform.position + pivot.forward * 1.5f - pivot.up * 0.6f;
        // orange exhaust trail
        var trailGo = new GameObject("Trail");
        trailGo.transform.SetParent(go.transform, false);
        var tr = trailGo.AddComponent<TrailRenderer>();
        tr.time = 0.6f;
        tr.widthCurve = new AnimationCurve(new Keyframe(0f, 0.35f), new Keyframe(1f, 0f));
        tr.minVertexDistance = 0.3f;
        if (Effects.I != null) tr.sharedMaterial = Effects.I.particleMaterial;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.85f, 0.6f), 0f), new GradientColorKey(new Color(1f, 0.35f, 0.1f), 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        tr.colorGradient = g;
        go.AddComponent<Missile>().Init(field, pivot.forward * 110f + velocity, Locked ? LockTarget : null);
        if (SoundManager.I) SoundManager.Play(SoundManager.I.torpedo, 0.6f, 1.35f);
    }

    void FireTorpedo()
    {
        torpedoes--;
        var t = Instantiate(torpedoPrefab).transform;
        // released from under the fuselage: it drops away with the ship's speed, then the motor lights
        t.position = transform.position + pivot.forward * 0.5f - pivot.up * 1.1f;
        Vector3 v = Velocity - pivot.up * 4f;
        t.rotation = Quaternion.LookRotation(pivot.forward, pivot.up);
        SetTorpedoMotor(t, false);
        shots.Add(new Shot { t = t, v = v, life = 3.4f, torpedo = true, dir = pivot.forward });
        if (SoundManager.I) SoundManager.Play(SoundManager.I.torpedo, 0.8f);
    }

    void UpdateShots(float dt)
    {
        for (int i = shots.Count - 1; i >= 0; i--)
        {
            var s = shots[i];
            if (s.torpedo)
            {
                s.age += dt;
                if (s.age >= TorpedoDrop)
                {
                    if (!s.lit) { s.lit = true; SetTorpedoMotor(s.t, true); }
                    // accelerates towards full speed along its launch direction (plus the ship's speed at launch)
                    Vector3 want = s.dir * torpedoSpeed + Velocity;
                    s.v = Vector3.MoveTowards(s.v, want, TorpedoAccel * dt);
                }
                if (s.v.sqrMagnitude > 1f) s.t.rotation = Quaternion.Slerp(s.t.rotation, Quaternion.LookRotation(s.v), 1f - Mathf.Exp(-8f * dt));
            }
            Vector3 a = s.t.position;
            Vector3 b = a + s.v * dt;
            s.life -= dt;
            bool hit;
            if (s.torpedo)
            {
                // proximity fuse: detonates near any target or at the end of its range
                hit = field != null && field.SegmentHitsTarget(a, b, 2.5f);
                if (hit || s.life <= 0f)
                {
                    field?.Detonate(b, torpedoBlastRadius);
                    Destroy(s.t.gameObject);
                    shots.RemoveAt(i);
                    continue;
                }
            }
            else
            {
                hit = field != null && field.LaserHit(a, b);
                if (hit || s.life <= 0f)
                {
                    s.t.gameObject.SetActive(false);
                    laserPool.Push(s.t);
                    shots.RemoveAt(i);
                    continue;
                }
            }
            s.t.position = b;
            shots[i] = s;
        }
    }

    // torpedo motor: exhaust particles, trail and tail glow only once it has dropped clear of the ship
    static void SetTorpedoMotor(Transform t, bool on)
    {
        foreach (var ps in t.GetComponentsInChildren<ParticleSystem>(true))
        {
            if (on) ps.Play(); else ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        foreach (var tr in t.GetComponentsInChildren<TrailRenderer>(true)) { tr.Clear(); tr.emitting = on; }
        var glow = t.Find("Glow");
        if (glow != null) glow.gameObject.SetActive(on);
    }

    // Bounce off a big asteroid: shoved away from its surface and slowed down
    public void Bounce(Vector3 centre, float radius)
    {
        Vector3 n = (transform.position - centre).normalized;
        transform.position = centre + n * (radius + 1.6f);
        knock = n * (speed * 0.9f + 10f);
        speed *= 0.5f;
        velocity *= 0.3f;
    }

    // returns true if the hit cost a shield
    public bool TakeHit()
    {
        if (invulnerable || destroyed) return false;
        shields--;
        invulnerable = true;
        invulnerableUntil = Time.time + 1.6f;
        if (cockpit != null && cockpit.isActiveAndEnabled) cockpit.OnHit();
        return true;
    }

    public bool IsDestroyed => destroyed;

    public void Explode()
    {
        destroyed = true;
        invulnerable = false;
        controlsEnabled = false;
        Boosting = false;
        visual.SetActive(false);
        if (cockpit != null) cockpit.gameObject.SetActive(false);
        // hide absolutely everything that belongs to the ship (engine glows, trails, lights)
        foreach (var r in GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        foreach (var l in GetComponentsInChildren<Light>(true)) l.enabled = false;
        foreach (var t in trails) if (t) t.emitting = false;
        if (engine != null) engine.Stop();
        if (cabin != null) cabin.Stop();
    }

    // Collision points: fuselage centre and both wing tips (radii in metres)
    public int CollisionPoints(Vector3[] points, float[] radii)
    {
        points[0] = transform.position;
        radii[0] = 0.75f;
        Vector3 right = pivot.right;
        points[1] = transform.position + right * 1.4f;
        radii[1] = 0.4f;
        points[2] = transform.position - right * 1.4f;
        radii[2] = 0.4f;
        return 3;
    }
}
