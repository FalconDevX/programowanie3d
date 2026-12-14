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
        public Vector3 offset;   // from the camera
        public ParticleSystem blink;
        public ParticleSystem.Particle[] blinkParts;
        public float phase;
        public float speed, reload, salvoTimer;
        public int salvo;
        public readonly List<Turret> turrets = new List<Turret>();
    }

    // a turbolaser turret on the deck: turns (yaw) and raises its twin barrels (pitch) towards the player and
    // fires from the barrel tips
    class Turret
    {
        public Transform root, yaw, pitch, muzzle, flash;
        public float flashTime;
    }

    class Bolt { public Transform t; public Vector3 v; public float life; }
    readonly List<Bolt> bolts = new List<Bolt>();
    readonly Stack<Transform> boltPool = new Stack<Transform>();
    GameObject boltTemplate;
    PlayerShip player;
    FieldSpawner field;
    GameManager game;
    Vector3 lastPlayerPos;
    Vector3 playerVel;
    readonly List<Material> engineMats = new List<Material>();

    const int Gunners = 2;            // only the destroyers nearest to the player open fire
    const float BoltSpeed = 650f;     // m/s - a few seconds of flight: you see it coming
    const float BoltRadius = 2.2f;    // hit radius of the heavy bolt
    readonly List<Ship> ships = new List<Ship>();

    Transform cam;

    // The fleet sits by the background planet, kilometres away, and keeps its place in view like the planet does
    // (it moves with the camera, cruising slowly on its own). The ships are huge (2-3.4 km) but farther than the
    // field, so they look smaller than the planet; the last one is partly hidden behind it.
    public static CapitalShips Create(Transform camera, Vector3 planetOffset, float planetSize, Material glow)
    {
        var prefab = Resources.Load<GameObject>("Lab6_StarDestroyer");
        if (prefab == null) { Debug.LogWarning("[Lab6] Star Destroyer prefab missing (rebuild scenes)"); return null; }
        var cs = new GameObject("Imperial Fleet").AddComponent<CapitalShips>();
        cs.cam = camera;
        var mark = Shader.Find("Lab6/StencilMark");
        // position from the camera (x side, y height, z ahead) and length (m): just outside the asteroid belt
        // (the field ends ~600 m from the route), 1.1-1.4 km away - close enough to tower over the rocks, small
        // enough to stay well below the planet's size on screen
        var plan = new[]
        {
            new Vector4(-1150f, 240f, 950f, 950f),
            new Vector4(1250f, 160f, 1450f, 1100f),
            new Vector4(-1050f, -200f, 2100f, 900f),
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
            var s = new Ship { t = t, offset = new Vector3(p.x, p.y, p.z), phase = i * 0.37f };
            // cruising alongside the route, bows angled a little in towards it
            float yaw = p.x < 0f ? 12f : -14f;
            t.rotation = Quaternion.Euler(i == 2 ? 3f : -2f, yaw, i == 1 ? 3f : -2f);
            t.localScale = Vector3.one * p.w;
            BuildTurrets(go, s);
            s.speed = i == 2 ? 16f : 12f;
            s.velocity = t.forward * s.speed;
            s.reload = Random.Range(4f, 8f);
            t.position = camera.position + s.offset;
            // far beyond the haze: tag the hull so the distance fog leaves it clear (like the planet)
            if (mark != null)
            {
                var mm = new Material(mark);
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
                {
                    var r = mf.GetComponent<MeshRenderer>();
                    if (r == null || mf.sharedMesh == null || r.sharedMaterial == null || !r.sharedMaterial.shader.name.StartsWith("HDRP/")) continue;
                    var m = new GameObject("Haze Mask");
                    m.transform.SetParent(mf.transform, false);
                    m.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    var mr = m.AddComponent<MeshRenderer>();
                    var mats = new Material[mf.sharedMesh.subMeshCount];
                    for (int k = 0; k < mats.Length; k++) mats[k] = mm;
                    mr.sharedMaterials = mats;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
            }
            if (glow != null)
            {
                cs.engineMats.Add(Engines(t, glow));
                Windows(go, glow, i);
                s.blink = RunningLights(go, glow, out s.blinkParts);
            }
            cs.ships.Add(s);
        }
        return cs;
    }

    // three big blue engine glows at the stern, camera-facing
    // three main engines and four smaller ones: a white-hot core in a wide blue halo, plus a long faint exhaust
    // plume behind each main engine; the shared material flickers (see LateUpdate)
    static Material Engines(Transform ship, Material glow)
    {
        var m = new Material(glow) { name = "SD Engine" };
        m.SetColor("_Color", new Color(0.6f, 0.85f, 3.2f, 1f));
        if (m.HasProperty("_Fresnel")) m.SetFloat("_Fresnel", 0f);
        var core = new Material(glow) { name = "SD Engine Core" };
        core.SetColor("_Color", new Color(3.5f, 4.2f, 6f, 1f));
        if (core.HasProperty("_Fresnel")) core.SetFloat("_Fresnel", 0f);
        var plume = new Material(glow) { name = "SD Engine Plume" };
        plume.SetColor("_Color", new Color(0.12f, 0.25f, 0.9f, 1f));
        if (plume.HasProperty("_Fresnel")) plume.SetFloat("_Fresnel", 0f);
        var bolt = BoltTexture();
        if (bolt != null) plume.mainTexture = bolt;
        var spots = new[]
        {
            new Vector4(-0.075f, -0.06f, 0.11f, 1f), new Vector4(0f, -0.06f, 0.13f, 1f), new Vector4(0.075f, -0.06f, 0.11f, 1f),
            new Vector4(-0.135f, -0.068f, 0.05f, 0f), new Vector4(0.135f, -0.068f, 0.05f, 0f),
            new Vector4(-0.038f, -0.112f, 0.045f, 0f), new Vector4(0.038f, -0.112f, 0.045f, 0f),
        };
        foreach (var sp in spots)
        {
            Billboard(ship, "Engine", m, new Vector3(sp.x, sp.y, -0.5f), sp.z);
            Billboard(ship, "Engine Core", core, new Vector3(sp.x, sp.y, -0.502f), sp.z * 0.45f);
            if (sp.w > 0f && bolt != null)
                for (int k = 0; k < 3; k++)
                {
                    var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    Destroy(q.GetComponent<Collider>());
                    q.name = "Engine Plume";
                    q.transform.SetParent(ship, false);
                    q.transform.localPosition = new Vector3(sp.x, sp.y, -0.62f);
                    q.transform.localRotation = Quaternion.Euler(0f, 0f, k * 60f) * Quaternion.Euler(90f, 0f, 0f);
                    q.transform.localScale = new Vector3(sp.z * 0.8f, 0.26f, 1f);
                    var r = q.GetComponent<MeshRenderer>();
                    r.sharedMaterial = plume;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
        }
        return m;
    }

    static void Billboard(Transform ship, string name, Material mat, Vector3 pos, float size)
    {
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(q.GetComponent<Collider>());
        q.name = name;
        q.transform.SetParent(ship, false);
        q.transform.localPosition = pos;
        q.transform.localScale = Vector3.one * size;
        var r = q.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        q.AddComponent<FaceCamera>().offset = 0f;
    }

    // the soft bolt sprite of the player's lasers (brightest along the centre line, fading at both ends)
    static Texture BoltTexture()
    {
        var ps = FindAnyObjectByType<PlayerShip>();
        if (ps == null || ps.laserPrefab == null) return null;
        var r = ps.laserPrefab.GetComponentInChildren<Renderer>();
        return r != null && r.sharedMaterial != null ? r.sharedMaterial.mainTexture : null;
    }

    // ------------------------------------------------------------------ turbolasers

    // turrets along both edges of the upper deck: in each slice along the length, the up-facing hull point
    // farthest out to the side (the deck edge), on both sides
    static void BuildTurrets(GameObject ship, Ship s)
    {
        var mesh = HullMesh(ship, out var toShip);
        if (mesh == null) { Debug.Log("[Lab6] turrets: no readable hull mesh"); return; }
        var v = mesh.vertices;
        const int Slices = 6;
        float z0 = -0.36f, z1 = 0.3f;
        var best = new Vector3[Slices * 2];
        var bestN = new Vector3[Slices * 2];
        var found = new bool[Slices * 2];
        // the mesh has no usable normals: take each triangle's own (sign-agnostic: the deck faces up either way)
        var tri = mesh.triangles;
        // first pass: the highest flat surface in each small (x,z) cell - so a turret never ends up on the
        // underside of an overhang, only on the open deck
        const float Cell = 0.012f;
        var top = new Dictionary<long, float>();
        long Key(Vector3 q) => ((long)Mathf.FloorToInt(q.x / Cell) << 32) ^ (uint)Mathf.FloorToInt(q.z / Cell);
        for (int ti = 0; ti + 2 < tri.Length; ti += 3)
        {
            Vector3 a0 = toShip.MultiplyPoint3x4(v[tri[ti]]), a1 = toShip.MultiplyPoint3x4(v[tri[ti + 1]]), a2 = toShip.MultiplyPoint3x4(v[tri[ti + 2]]);
            Vector3 c = (a0 + a1 + a2) / 3f;
            foreach (var q in new[] { a0, a1, a2, c })
            {
                long key = Key(q);
                if (!top.TryGetValue(key, out float y) || q.y > y) top[key] = q.y;
            }
        }
        for (int ti = 0; ti + 2 < tri.Length; ti += 3)
        {
            Vector3 a0 = toShip.MultiplyPoint3x4(v[tri[ti]]), a1 = toShip.MultiplyPoint3x4(v[tri[ti + 1]]), a2 = toShip.MultiplyPoint3x4(v[tri[ti + 2]]);
            Vector3 nn = Vector3.Cross(a1 - a0, a2 - a0);
            if (nn.sqrMagnitude < 1e-14f) continue;
            nn.Normalize();
            if (nn.y < 0f) nn = -nn;
            if (nn.y < 0.9f) continue;
            Vector3 p = (a0 + a1 + a2) / 3f;
            if (top.TryGetValue(Key(p), out float ty) && p.y < ty - 0.002f) continue;
            if (p.z < z0 || p.z >= z1) continue;
            int slice = Mathf.Clamp((int)((p.z - z0) / (z1 - z0) * Slices), 0, Slices - 1);
            int k = slice * 2 + (p.x < 0f ? 0 : 1);
            if (!found[k] || Mathf.Abs(p.x) > Mathf.Abs(best[k].x) + 0.002f) { best[k] = p; bestN[k] = nn; found[k] = true; }
        }
        var mr = ship.GetComponentInChildren<MeshRenderer>();
        var hull = mr != null ? mr.sharedMaterial : null;
        var cyl = BuiltIn(PrimitiveType.Cylinder);
        var cube = BuiltIn(PrimitiveType.Cube);
        var flashMat = new Material(Shader.Find("Lab6/Glow")) { name = "Turret Flash" };
        flashMat.SetColor("_Color", new Color(3f, 14f, 3.5f, 1f));
        var flashTex = FlashTexture();
        flashMat.mainTexture = flashTex;
        for (int k = 0; k < best.Length; k++)
        {
            if (!found[k]) continue;
            var tr = new Turret();
            tr.root = new GameObject("Turbolaser Turret").transform;
            tr.root.SetParent(ship.transform, false);
            // pulled in a touch from the very edge, standing on the deck
            Vector3 pos = best[k] - new Vector3(Mathf.Sign(best[k].x) * 0.004f, 0f, 0f);
            tr.root.localPosition = pos;
            tr.root.localRotation = Quaternion.FromToRotation(Vector3.up, bestN[k]);
            tr.root.localScale = Vector3.one * 2f;   // ~20 m turrets on a 1 km hull
            tr.yaw = new GameObject("Yaw").transform;
            tr.yaw.SetParent(tr.root, false);
            Piece(tr.yaw, cyl, hull, new Vector3(0f, 0.002f, 0f), new Vector3(0.011f, 0.002f, 0.011f));      // base ring
            Piece(tr.yaw, cube, hull, new Vector3(0f, 0.005f, -0.001f), new Vector3(0.009f, 0.004f, 0.008f)); // housing
            tr.pitch = new GameObject("Pitch").transform;
            tr.pitch.SetParent(tr.yaw, false);
            tr.pitch.localPosition = new Vector3(0f, 0.0055f, 0.002f);
            foreach (float x in new[] { -0.0022f, 0.0022f })
                Piece(tr.pitch, cube, hull, new Vector3(x, 0f, 0.008f), new Vector3(0.0014f, 0.0014f, 0.016f));   // twin barrels
            tr.muzzle = new GameObject("Muzzle").transform;
            tr.muzzle.SetParent(tr.pitch, false);
            tr.muzzle.localPosition = new Vector3(0f, 0f, 0.017f);
            // muzzle flash (hidden until it fires)
            var fq = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(fq.GetComponent<Collider>());
            fq.name = "Muzzle Flash";
            fq.transform.SetParent(tr.muzzle, false);
            fq.transform.localScale = Vector3.one * 0.03f;
            var fr = fq.GetComponent<MeshRenderer>();
            fr.sharedMaterial = flashMat;
            fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            fq.AddComponent<FaceCamera>().offset = 0f;
            fq.SetActive(false);
            tr.flash = fq.transform;
            s.turrets.Add(tr);
        }
        Debug.Log($"[Lab6] {ship.name}: {s.turrets.Count} turbolaser turrets");
    }

    static void Piece(Transform parent, Mesh mesh, Material mat, Vector3 pos, Vector3 scale)
    {
        var go = new GameObject("Part");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    static readonly Dictionary<PrimitiveType, Mesh> builtIn = new Dictionary<PrimitiveType, Mesh>();
    static Mesh BuiltIn(PrimitiveType type)
    {
        if (builtIn.TryGetValue(type, out var m) && m != null) return m;
        var go = GameObject.CreatePrimitive(type);
        m = go.GetComponent<MeshFilter>().sharedMesh;
        Destroy(go);
        builtIn[type] = m;
        return m;
    }

    static Texture2D flashTex;
    static Texture2D FlashTexture()
    {
        if (flashTex != null) return flashTex;
        const int S = 64;
        flashTex = new Texture2D(S, S, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[S * S];
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float u = x / (S - 1f) * 2f - 1f, w = y / (S - 1f) * 2f - 1f;
                float r = Mathf.Sqrt(u * u + w * w);
                float c = Mathf.Exp(-r * r * 18f) + Mathf.Exp(-r * r * 4f) * 0.3f;
                c *= Mathf.Clamp01((1f - r) * 3f);
                px[y * S + x] = new Color(c, c, c, 1f);
            }
        flashTex.SetPixels(px);
        flashTex.Apply(true);
        return flashTex;
    }

    // turn every turret towards the player (smoothly), fade the muzzle flashes
    void AimTurrets(Vector3 target, float dt)
    {
        foreach (var s in ships)
            foreach (var tr in s.turrets)
            {
                if (tr.root == null) continue;
                Vector3 local = tr.root.InverseTransformDirection(target - tr.muzzle.position);
                float yawDeg = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                float elev = Mathf.Clamp(Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg, -8f, 80f);
                tr.yaw.localRotation = Quaternion.RotateTowards(tr.yaw.localRotation, Quaternion.Euler(0f, yawDeg, 0f), 40f * dt);
                tr.pitch.localRotation = Quaternion.RotateTowards(tr.pitch.localRotation, Quaternion.Euler(-elev, 0f, 0f), 30f * dt);
                if (tr.flash.gameObject.activeSelf)
                {
                    tr.flashTime -= dt;
                    float k = Mathf.Clamp01(tr.flashTime / 0.18f);
                    tr.flash.localScale = Vector3.one * 0.03f * (0.6f + 0.8f * k);
                    if (tr.flashTime <= 0f) tr.flash.gameObject.SetActive(false);
                }
            }
    }

    // the turret that fires: one that can see the player over the deck (above its own horizon), and roughly
    // already pointing there; otherwise any
    Turret PickTurret(Ship s, Vector3 target)
    {
        Turret best = null;
        float bestScore = float.NegativeInfinity;
        foreach (var tr in s.turrets)
        {
            if (tr.root == null) continue;
            Vector3 d = (target - tr.muzzle.position).normalized;
            float above = Vector3.Dot(d, tr.root.up);
            float facing = Vector3.Dot(d, tr.muzzle.forward);
            float score = (above > -0.05f ? 1f : -1f) + facing + Random.value * 0.6f;
            if (score > bestScore) { bestScore = score; best = tr; }
        }
        return best;
    }

    GameObject BoltTemplate()
    {
        if (boltTemplate != null) return boltTemplate;
        var glow = Shader.Find("Lab6/Glow");
        var tex = BoltTexture();
        var root = new GameObject("Turbolaser Bolt");
        root.SetActive(false);
        root.transform.SetParent(transform, false);
        var core = new Material(glow) { name = "Turbolaser Core", mainTexture = tex };
        core.SetColor("_Color", new Color(4f, 18f, 4.5f, 1f));
        var halo = new Material(glow) { name = "Turbolaser Halo", mainTexture = tex };
        halo.SetColor("_Color", new Color(0.15f, 2.2f, 0.25f, 1f));
        for (int i = 0; i < 3; i++)
        {
            var rot = Quaternion.Euler(0f, 0f, i * 60f) * Quaternion.Euler(90f, 0f, 0f);
            foreach (var (mat, w, l) in new[] { (core, 1.1f, 38f), (halo, 6f, 48f) })
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(q.GetComponent<Collider>());
                q.transform.SetParent(root.transform, false);
                q.transform.localRotation = rot;
                q.transform.localScale = new Vector3(w, l, 1f);
                var r = q.GetComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }
        var lgo = new GameObject("Bolt Light");
        lgo.transform.SetParent(root.transform, false);
        var l2 = Lab6Render.AddLight(lgo, LightType.Point);
        l2.color = new Color(0.35f, 1f, 0.4f);
        l2.range = 70f;
        l2.intensity = Lab6Render.Lux(40f);
        l2.shadows = LightShadows.None;
        boltTemplate = root;
        return root;
    }

    void Fire(Ship s)
    {
        // from the tip of a turret's barrels
        var turret = PickTurret(s, player.transform.position);
        Vector3 from = turret != null ? turret.muzzle.position
                                      : s.t.TransformPoint(new Vector3(Random.Range(-0.09f, 0.09f), 0.05f, Random.Range(-0.3f, 0.25f)));
        if (turret != null) { turret.flash.gameObject.SetActive(true); turret.flashTime = 0.18f; }
        Vector3 target = player.transform.position;
        float tFlight = (target - from).magnitude / BoltSpeed;
        for (int k = 0; k < 3; k++) tFlight = (player.transform.position + playerVel * tFlight - from).magnitude / BoltSpeed;
        float dist = (target - from).magnitude;
        // they lead the target, but the gunners are far away: a spread of ~10-20 m around the aim point
        Vector3 aim = player.transform.position + playerVel * tFlight + Random.insideUnitSphere * (9f + dist * 0.006f);
        Vector3 v = (aim - from).normalized * BoltSpeed;
        var t = boltPool.Count > 0 ? boltPool.Pop() : Instantiate(BoltTemplate(), transform).transform;
        t.gameObject.SetActive(true);
        t.SetPositionAndRotation(from, Quaternion.LookRotation(v));
        bolts.Add(new Bolt { t = t, v = v, life = dist / BoltSpeed + 3f });
        if (SoundManager.I) SoundManager.Play(SoundManager.I.laser, 0.55f, Random.Range(0.38f, 0.45f));
    }

    void UpdateBolts(float dt)
    {
        for (int i = bolts.Count - 1; i >= 0; i--)
        {
            var b = bolts[i];
            Vector3 a = b.t.position, c = a + b.v * dt;
            b.life -= dt;
            bool done = b.life <= 0f || (field != null && field.TurbolaserStep(a, c, BoltRadius));
            if (done)
            {
                b.t.gameObject.SetActive(false);
                boltPool.Push(b.t);
                bolts.RemoveAt(i);
                continue;
            }
            b.t.position = c;
        }
    }

    readonly List<Ship> byDistance = new List<Ship>();

    void Combat(float dt)
    {
        if (player == null) { player = FindAnyObjectByType<PlayerShip>(); field = FindAnyObjectByType<FieldSpawner>(); game = FindAnyObjectByType<GameManager>(); if (player != null) lastPlayerPos = player.transform.position; }
        if (player == null || dt <= 0f) return;
        Vector3 pp = player.transform.position;
        playerVel = Vector3.Lerp(playerVel, (pp - lastPlayerPos) / dt, 1f - Mathf.Exp(-6f * dt));
        lastPlayerPos = pp;

        // every destroyer slowly swings round to bring its broadside (its turrets) to bear on the player
        foreach (var s in ships)
        {
            if (s.t == null) continue;
            Vector3 to = pp - s.t.position; to.y = 0f;
            if (to.sqrMagnitude < 1f) continue;
            Vector3 side = Vector3.Cross(Vector3.up, to.normalized);
            if (Vector3.Dot(side, s.t.forward) < 0f) side = -side;
            var want = Quaternion.LookRotation(side, Vector3.up) * Quaternion.Euler(-2f, 0f, 2f);
            s.t.rotation = Quaternion.RotateTowards(s.t.rotation, want, 1.4f * dt);
            s.velocity = s.t.forward * s.speed;
        }

        AimTurrets(pp + playerVel * 1.5f, dt);
        bool live = game != null && game.State == GameManager.GameStateKind.Playing && !player.IsDestroyed;
        byDistance.Clear();
        byDistance.AddRange(ships);
        byDistance.Sort((x, y) => (x.t.position - pp).sqrMagnitude.CompareTo((y.t.position - pp).sqrMagnitude));
        for (int i = 0; i < byDistance.Count; i++)
        {
            var s = byDistance[i];
            s.reload -= dt;
            if (!live || i >= Gunners) continue;
            if (s.salvo > 0)
            {
                s.salvoTimer -= dt;
                if (s.salvoTimer <= 0f) { Fire(s); s.salvo--; s.salvoTimer = 0.45f; }
            }
            else if (s.reload <= 0f)
            {
                // slow to fire but heavy: a salvo of three, then a long recharge
                s.salvo = 3;
                s.salvoTimer = 0f;
                s.reload = Random.Range(7f, 11f);
            }
        }
        UpdateBolts(dt);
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

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        Combat(dt);
        // engine flicker
        float f = 0.85f + 0.15f * Mathf.PerlinNoise(Time.time * 7f, 0.3f);
        foreach (var em in engineMats) if (em != null) em.SetColor("_Color", new Color(0.6f, 0.85f, 3.2f, 1f) * f);
        foreach (var s in ships)
        {
            if (s.t == null) continue;
            s.offset += s.velocity * dt;
            if (cam != null) s.t.position = cam.position + s.offset;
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
