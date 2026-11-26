using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// Player's starfighter with "mouse aim" control like in War Thunder: the mouse rotates a free aiming direction
// (the camera follows it, so the crosshair never gets stuck at the screen edge) and the ship turns towards it and
// flies wherever it points, always moving at full speed. LMB / Space - lasers, RMB / F - proton torpedo.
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
    public float turnRate = 3.4f;          // how quickly the ship turns towards the aim direction
    public float maxYaw = 75f;             // the aim can't turn further than this from the route (+Z)
    public float maxPitch = 65f;
    public float aimDistance = 80f;        // distance of the aiming point shown by the crosshair
    public Vector2 bounds = new Vector2(16f, 9.5f);   // edge of the asteroid field - the ship cannot leave it

    [Header("Weapons")]
    public float fireInterval = 0.11f;
    public float laserSpeed = 260f;
    public float laserLifetime = 1.4f;
    public float torpedoSpeed = 140f;
    public float torpedoInterval = 0.8f;
    public float torpedoBlastRadius = 11f;

    [HideInInspector] public bool controlsEnabled;
    [HideInInspector] public int shields = 3;
    [HideInInspector] public int torpedoes = 5;
    public const int MaxShields = 3;
    public const int MaxTorpedoes = 5;

    public float Z => transform.position.z;
    public Vector3 AimDirection { get; private set; } = Vector3.forward;
    public float Roll { get; private set; }
    public Quaternion AimRotation => Quaternion.Euler(aimPitch, aimYaw, 0f);   // where the mouse is aiming
    public Quaternion Heading => heading;
    public bool AtBoundary { get; private set; }                                     // where the ship is flying
    public Vector3 Velocity => heading * Vector3.forward * speed;
    public FieldSpawner field;

    float aimYaw, aimPitch, yawRate;
    Quaternion heading = Quaternion.identity;
    Vector2 vel;
    float fireCooldown, torpedoCooldown;
    int cannonIndex;
    float invulnerableUntil;
    bool invulnerable, destroyed;
    AudioSource engine;

    struct Shot { public Transform t; public Vector3 v; public float life; public bool torpedo; }
    readonly List<Shot> shots = new List<Shot>();
    readonly Stack<Transform> laserPool = new Stack<Transform>();

    void Awake() => engine = GetComponent<AudioSource>();

    void Start()
    {
        if (engine != null) engine.Play();
    }

    public void SetView(bool fromCockpit)
    {
        if (destroyed) return;
        visual.SetActive(!fromCockpit);
        if (cockpit != null) cockpit.gameObject.SetActive(fromCockpit);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        if (engine != null)
        {
            engine.volume = destroyed ? 0f : 0.35f * Settings.SfxVolume;
            engine.pitch = 0.8f + speed / 100f + Mathf.Abs(vel.x) * 0.002f;
        }
        if (destroyed) { UpdateShots(dt); return; }

        // ---- mouse aim: mouse movement rotates the aim direction (no screen edges - the camera follows it)
        if (controlsEnabled && Mouse.current != null)
        {
            Vector2 d = Mouse.current.delta.ReadValue() * (0.06f * Settings.MouseSensitivity);
            if (Settings.InvertY) d.y = -d.y;
            aimYaw = Mathf.Clamp(aimYaw + d.x, -maxYaw, maxYaw);
            aimPitch = Mathf.Clamp(aimPitch - d.y, -maxPitch, maxPitch);
        }

        // ---- the ship turns towards the aim and flies where its nose points
        float oldYaw = heading.eulerAngles.y;
        heading = Quaternion.Slerp(heading, AimRotation, 1f - Mathf.Exp(-turnRate * dt));
        // move, but stay inside the asteroid field: at the edge the sideways motion turns into forward motion
        Vector3 step = heading * Vector3.forward * (speed * dt);
        Vector3 p0 = transform.position;
        Vector3 p1 = p0 + step;
        float cx = Mathf.Clamp(p1.x, -bounds.x, bounds.x);
        float cy = Mathf.Clamp(p1.y, -bounds.y, bounds.y);
        AtBoundary = cx != p1.x || cy != p1.y;
        if (AtBoundary)
        {
            float lateral = new Vector2(cx - p0.x, cy - p0.y).magnitude;
            float total = speed * dt;
            p1 = new Vector3(cx, cy, p0.z + Mathf.Sqrt(Mathf.Max(0f, total * total - lateral * lateral)));
        }
        transform.position = p1;
        yawRate = Mathf.Lerp(yawRate, Mathf.DeltaAngle(oldYaw, heading.eulerAngles.y) / dt, 1f - Mathf.Exp(-8f * dt));

        // banking follows the turn rate
        Roll = Mathf.Clamp(-yawRate * 1.1f, -70f, 70f);
        pivot.localRotation = heading * Quaternion.Euler(0f, 0f, Roll);
        vel = new Vector2(yawRate, 0f);

        // world-space firing direction (includes the ship's own velocity)
        AimDirection = (pivot.forward * laserSpeed + Velocity).normalized;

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
        var mouse = Mouse.current;
        var kb = Keyboard.current;
        bool fire = controlsEnabled && ((mouse != null && mouse.leftButton.isPressed) || (kb != null && kb.spaceKey.isPressed));
        bool torpedo = controlsEnabled && ((mouse != null && mouse.rightButton.wasPressedThisFrame) || (kb != null && kb.fKey.wasPressedThisFrame));
        if (fire && fireCooldown <= 0f)
        {
            fireCooldown = fireInterval;
            FireLasers();
        }
        if (torpedo && torpedoCooldown <= 0f && torpedoes > 0)
        {
            torpedoCooldown = torpedoInterval;
            FireTorpedo();
        }
        UpdateShots(dt);
    }

    void FireLasers()
    {
        // two opposite cannons at once, alternating with the other pair
        int a = cannonIndex % 2 == 0 ? 0 : 1;
        int b = 3 - a;
        cannonIndex++;
        foreach (int i in new[] { a, b })
        {
            if (i >= cannons.Length) continue;
            var t = laserPool.Count > 0 ? laserPool.Pop() : Instantiate(laserPrefab).transform;
            t.gameObject.SetActive(true);
            t.position = cannons[i].position;
            Vector3 v = pivot.forward * laserSpeed + Velocity;
            t.rotation = Quaternion.LookRotation(v);
            shots.Add(new Shot { t = t, v = v, life = laserLifetime });
        }
        if (SoundManager.I) SoundManager.Play(SoundManager.I.laser, 0.35f, Random.Range(0.95f, 1.08f));
    }

    void FireTorpedo()
    {
        torpedoes--;
        var t = Instantiate(torpedoPrefab).transform;
        t.position = transform.position + pivot.forward * 1.5f - pivot.up * 0.3f;
        Vector3 v = pivot.forward * torpedoSpeed + Velocity;
        t.rotation = Quaternion.LookRotation(v);
        shots.Add(new Shot { t = t, v = v, life = 3f, torpedo = true });
        if (SoundManager.I) SoundManager.Play(SoundManager.I.torpedo, 0.8f);
    }

    void UpdateShots(float dt)
    {
        for (int i = shots.Count - 1; i >= 0; i--)
        {
            var s = shots[i];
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

    public void Explode()
    {
        destroyed = true;
        controlsEnabled = false;
        visual.SetActive(false);
        if (cockpit != null) cockpit.gameObject.SetActive(false);
        foreach (var t in trails) if (t) t.emitting = false;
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
