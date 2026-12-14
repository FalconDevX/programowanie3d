using System.Collections.Generic;
using UnityEngine;

// Asteroid field for the race from A (start) to B (finish gate). Space is split into cubic cells; every cell's
// content (rocks of very different sizes, nitro crystals, shields) is generated deterministically from its
// coordinates. The WHOLE map - a cylinder of MapRadius around the route, from behind the start to past the gate -
// is built while the level loads, so nothing appears or disappears while flying. Free flight: no tube.
// Also: enemies, collisions, weapon hits.
public class FieldSpawner : MonoBehaviour
{
    public GameObject[] asteroidPrefabs;
    public GameObject enemyPrefab;
    public GameObject shieldPrefab;
    public GameObject crystalPrefab;

    const float CellSize = 60f;
    // the pre-built map: every cell whose centre lies within MapRadius of the route's axis (A -> B, plus a margin)
    public const float MapRadius = 600f;
    const float CoreRadius = 320f;      // beyond this only medium / big rocks (the far field - cheaper, still dense-looking)
    const float MapMargin = 150f;       // field continues this far behind A and past B
    const float SpinRadius = 220f;      // only rocks this close to the ship turn (thousands of Updates saved)
    static float SpawnRadius => 350f * Settings.ViewMultiplier;   // (enemy clean-up distance)
    static float DespawnRadius => SpawnRadius + 50f;
    const float SmallRock = 2.5f;
    // all field rocks are this much bigger than the level's radii. Was 2.4 when every prefab was a loose cluster
    // of ~8 pebbles (each ~0.2 of the prefab's radius); now one prefab = one solid rock, so smaller and more of them
    const float RockScale = 1.2f;
    const float RockCountScale = 1.6f;
    const float StartClear = 40f;       // empty bubble around point A
    const float GateClear = 32f;        // empty bubble around the finish gate B
    public static float ViewDistance => SpawnRadius;

    // (the old invisible flight tube - kept only as an API that is always switched off: free flight)
    public const float TunnelRadius = 380f;
    public const int RockLayer = 29;                       // rocks' collision shapes
    const int RockMask = 1 << RockLayer;
    readonly Collider[] overlap = new Collider[32];

    static Asteroid RockOf(Collider c) => c != null ? c.GetComponentInParent<Asteroid>() : null;
    const float FunnelEndRadius = 8f;     // tube radius at the gate itself (smaller than the gate's 12 m)
    const float FunnelSlope = 0.55f;      // how fast the funnel widens with distance before the gate
    const float PickupRadius = 160f;      // pickups stay near the route's axis so they can still be found

    // free flight: the tube is gone (setting it again re-enables the old confinement)
    public bool TunnelEnabled { get; set; } = false;

    public float TunnelRadiusAt(float z) => !TunnelEnabled ? float.PositiveInfinity :
        Mathf.Min(TunnelRadius, FunnelEndRadius + Mathf.Max(0f, gatePos.z - z) * FunnelSlope);

    static float Radial(Vector3 p) => new Vector2(p.x, p.y).magnitude;

    LevelDefinition level;
    PlayerShip player;
    GameManager game;
    Transform cam;
    Vector3 gatePos;
    int seed;

    readonly List<Asteroid> asteroids = new List<Asteroid>();
    readonly List<EnemyFighter> enemies = new List<EnemyFighter>();
    readonly List<Pickup> pickups = new List<Pickup>();

    // streamed cells: what lives in them, and which of their objects were destroyed / collected for good
    readonly Dictionary<Vector3Int, List<GameObject>> cells = new Dictionary<Vector3Int, List<GameObject>>();
    readonly HashSet<long> removed = new HashSet<long>();
    readonly Dictionary<GameObject, long> ids = new Dictionary<GameObject, long>();
    readonly List<Vector3Int> queue = new List<Vector3Int>();
    readonly HashSet<Vector3Int> detailed = new HashSet<Vector3Int>();

    float enemyTimer;

    // Rock pool: every field rock is created once (most of them on the loading screen) and afterwards only
    // switched off / moved / switched on again - no Instantiate / Destroy while flying, so no hitches.
    Stack<Asteroid>[] pool;
    readonly Dictionary<GameObject, List<GameObject>> owner = new Dictionary<GameObject, List<GameObject>>();
    Transform poolRoot;

    Asteroid TakeRock(int prefab, Vector3 pos)
    {
        var st = pool[prefab];
        Asteroid a;
        if (st.Count > 0)
        {
            a = st.Pop();
            a.transform.SetPositionAndRotation(pos, Quaternion.identity);
            a.gameObject.SetActive(true);
        }
        else
        {
            a = Instantiate(asteroidPrefabs[prefab], pos, Quaternion.identity, transform).GetComponent<Asteroid>();
            a.poolIndex = prefab;
        }
        return a;
    }

    // fragments of broken rocks: plain low-poly chunks (the rocks' crudest mesh) reused from a pool
    readonly Stack<Fragment> fragPool = new Stack<Fragment>();

    Fragment TakeFragment()
    {
        Fragment f;
        while (fragPool.Count > 0)
        {
            f = fragPool.Pop();
            if (f != null) { f.gameObject.SetActive(true); return f; }
        }
        var src = asteroidPrefabs[Random.Range(0, asteroidPrefabs.Length)];
        var lodT = src.transform.Find("LOD1");   // proper rock shape for the pieces (the crudest mesh looked bad)
        var mf = lodT != null ? lodT.GetComponent<MeshFilter>() : src.GetComponentInChildren<MeshFilter>();
        var go = new GameObject("Fragment");
        go.transform.SetParent(transform, false);
        var child = new GameObject("Mesh");
        child.transform.SetParent(go.transform, false);
        child.transform.localPosition = mf.transform.localPosition;
        child.transform.localScale = mf.transform.localScale;
        child.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
        var r = child.AddComponent<MeshRenderer>();
        r.sharedMaterial = mf.GetComponent<MeshRenderer>().sharedMaterial;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        f = go.AddComponent<Fragment>();
        f.done = x => { x.gameObject.SetActive(false); fragPool.Push(x); };
        return f;
    }

    void ReleaseRock(Asteroid a)
    {
        if (a == null) return;
        if (a.poolIndex < 0) { Destroy(a.gameObject); return; }
        a.gameObject.SetActive(false);
        pool[a.poolIndex].Push(a);
    }

    // extra inactive rocks made up front, so turning / speeding up never has to create new ones
    void PrewarmPool(int extraPerPrefab)
    {
        for (int i = 0; i < asteroidPrefabs.Length; i++)
            for (int k = 0; k < extraPerPrefab; k++)
            {
                var a = Instantiate(asteroidPrefabs[i], new Vector3(0f, -9000f, 0f), Quaternion.identity, transform).GetComponent<Asteroid>();
                a.poolIndex = i;
                a.gameObject.SetActive(false);
                pool[i].Push(a);
            }
    }

    // enemy green lasers
    struct EnemyShot { public Transform t; public Vector3 v; public float life; }
    readonly List<EnemyShot> enemyShots = new List<EnemyShot>();
    readonly Stack<Transform> enemyShotPool = new Stack<Transform>();
    GameObject greenLaser;
    const float EnemyLaserSpeed = 170f;
    const int MaxEnemies = 4;
    readonly Vector3[] pts = new Vector3[4];
    readonly float[] radii = new float[4];

    public void Init(LevelDefinition def, PlayerShip p, GameManager g, Transform camera, Vector3 finish)
    {
        level = def;
        player = p;
        game = g;
        cam = camera;
        gatePos = finish;
        seed = System.Array.IndexOf(Levels.All, def) * 7919 + 17;
        enemyTimer = 2.5f;   // the first fighters show up early
        pool = new Stack<Asteroid>[asteroidPrefabs.Length];
        for (int i = 0; i < pool.Length; i++) pool[i] = new Stack<Asteroid>();
        BuildMap();   // the whole level, once, during loading - nothing is generated while flying
    }

    void Update()
    {
        if (player == null) return;
        SpinNearby();
        Physics.SyncTransforms();  // rocks turn / were destroyed - shots and collisions test their current shapes
        CleanupMoving();
        if (game.State == GameManager.GameStateKind.Playing)
        {
            Collisions();
            SpawnEnemies();
            EnemyAI();
        }
        UpdateEnemyShots();
    }

    // ------------------------------------------------------------------ streaming

    static Vector3Int CellOf(Vector3 p) =>
        new Vector3Int(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.y / CellSize), Mathf.FloorToInt(p.z / CellSize));

    static Vector3 CellCentre(Vector3Int c) => ((Vector3)c + Vector3.one * 0.5f) * CellSize;

    // Every cell of the level's map, nearest to the start first (so the first view is complete even if a later
    // step were cut short). Rocks are deterministic per cell, exactly as before - just all made up front.
    void BuildMap()
    {
        if (level.density <= 0f) return;   // the training sector: the tutorial places everything itself
        float zMin = -MapMargin, zMax = gatePos.z + MapMargin;
        int r = Mathf.CeilToInt(MapRadius / CellSize);
        int z0 = Mathf.FloorToInt(zMin / CellSize), z1 = Mathf.FloorToInt(zMax / CellSize);
        var all = new List<Vector3Int>();
        for (int z = z0; z <= z1; z++)
            for (int x = -r - 1; x <= r; x++)
                for (int y = -r - 1; y <= r; y++)
                {
                    var c = new Vector3Int(x, y, z);
                    if (Radial(CellCentre(c)) <= MapRadius) all.Add(c);
                }
        all.Sort((a, b) => CellCentre(a).sqrMagnitude.CompareTo(CellCentre(b).sqrMagnitude));
        foreach (var c in all) Load(c);
        spinOn.Clear();
        Debug.Log($"[Lab6] map built: {all.Count} cells, {asteroids.Count} rocks, {pickups.Count} pickups");
    }

    // rocks turn slowly - but only the ones near the ship (the rest keep their pose, nobody can tell)
    readonly HashSet<Asteroid> spinOn = new HashSet<Asteroid>();
    readonly List<Asteroid> spinOff = new List<Asteroid>();
    Vector3Int spinCell = new Vector3Int(int.MinValue, 0, 0);

    void SpinNearby()
    {
        Vector3Int pc = CellOf(player.transform.position);
        if (pc == spinCell) return;
        spinCell = pc;
        int k = Mathf.CeilToInt(SpinRadius / CellSize);
        var now = new HashSet<Asteroid>();
        for (int x = -k; x <= k; x++)
            for (int y = -k; y <= k; y++)
                for (int z = -k; z <= k; z++)
                    if (cells.TryGetValue(new Vector3Int(pc.x + x, pc.y + y, pc.z + z), out var list))
                        foreach (var go in list)
                            if (go != null && go.activeSelf && go.TryGetComponent(out Asteroid a)) now.Add(a);
        spinOff.Clear();
        foreach (var a in spinOn) if (a == null || !now.Contains(a)) spinOff.Add(a);
        foreach (var a in spinOff) { if (a != null) a.enabled = false; spinOn.Remove(a); }
        foreach (var a in now) if (spinOn.Add(a)) a.enabled = true;
    }

    void Unload(Vector3Int c)
    {
        foreach (var go in cells[c])
        {
            if (go == null) continue;
            ids.Remove(go);
            var a = go.GetComponent<Asteroid>();
            if (a) { asteroids.Remove(a); owner.Remove(go); ReleaseRock(a); continue; }
            var pk = go.GetComponent<Pickup>();
            if (pk) pickups.Remove(pk);
            Destroy(go);
        }
        cells.Remove(c);
        detailed.Remove(c);
    }

    static long Id(Vector3Int c, int i) =>
        ((long)(c.x & 0xFFFF) << 44) | ((long)(c.y & 0xFFFF) << 28) | ((long)(c.z & 0xFFFF) << 12) | (long)(i & 0xFFF);

    bool Blocked(Vector3 p, float r) =>
        (p - Vector3.zero).magnitude < StartClear + r || (p - gatePos).magnitude < GateClear + r;

    void Load(Vector3Int c)
    {
        var list = new List<GameObject>();
        cells[c] = list;
        detailed.Add(c);
        LoadRocks(c, list, smallOnly: false, includeSmall: true);
        if (level.density > 0f) LoadPickups(c, list);   // the training sector has none - the tutorial places them
    }

    // Deterministic: the same cell always yields the same rocks. Small rocks can be added later (smallOnly).
    void LoadRocks(Vector3Int c, List<GameObject> list, bool smallOnly, bool includeSmall = true)
    {
        var rng = new System.Random(seed ^ (c.x * 73856093) ^ (c.y * 19349663) ^ (c.z * 83492791));
        float R() => (float)rng.NextDouble();
        Vector3 origin = (Vector3)c * CellSize;
        Vector3 RandomPoint() => origin + new Vector3(R(), R(), R()) * CellSize;
        int index = 0;

        // a giant now and then - the field's landmarks you have to go around
        Vector3 giantPos = Vector3.zero;
        float giantR = 0f;
        if (R() < 0.10f)
        {
            giantR = Mathf.Lerp(18f, 45f, R());
            giantPos = RandomPoint();
            // a giant must never plug the route itself - push it sideways so it towers next to the line A -> B
            float clear = giantR + 30f;
            float rad = Radial(giantPos);
            if (rad < clear)
            {
                Vector2 dir = rad > 0.01f ? new Vector2(giantPos.x, giantPos.y) / rad : new Vector2(R() - 0.5f, 1f).normalized;
                giantPos = new Vector3(dir.x * clear, dir.y * clear, giantPos.z);
            }
            if (Blocked(giantPos, giantR) || (!smallOnly && Overlaps(c, giantPos, giantR))) giantR = 0f;
            else if (!smallOnly) Place(list, c, index, giantPos, giantR);
        }
        index++;

        // rocks of every size
        // fewer but bigger rocks (bigger rocks fill the view - the count is lower so the route stays flyable)
        int count = Mathf.RoundToInt(level.density * 0.075f * RockCountScale * Mathf.Lerp(0.5f, 1.5f, R()));
        for (int i = 0; i < count; i++, index++)
        {
            float t = R();
            // few but big: 10 % small, 50 % medium, 40 % large
            // (the smallest are still solid boulders - no gravel)
            float r = t < 0.10f ? Mathf.Lerp(level.maxRadius * 0.75f, level.maxRadius * 1.2f, R())
                    : t < 0.60f ? Mathf.Lerp(level.maxRadius * 1.2f, level.maxRadius * 3f, R())
                    : Mathf.Lerp(7f, 16f, R());
            r *= RockScale;
            Vector3 p = RandomPoint();
            if (Blocked(p, r)) continue;
            if (giantR > 0f && (p - giantPos).magnitude < giantR + r + 1f) continue;
            bool small = r < SmallRock;
            if (smallOnly ? !small : (small && !includeSmall)) continue;
            if (Radial(p) > CoreRadius && r < level.maxRadius * 1.2f * RockScale) continue;
            if (Overlaps(c, p, r)) continue;   // rocks used to sink into each other (half or wholly hidden)
            Place(list, c, index, p, r);
        }
    }

    void LoadPickups(Vector3Int c, List<GameObject> list)
    {
        var rng = new System.Random(~(seed ^ (c.x * 73856093) ^ (c.y * 19349663) ^ (c.z * 83492791)));
        float R() => (float)rng.NextDouble();
        // pickups only inside the tube, where the player can actually reach them.
        // Rolled once per 60 m slice of the route (the slice is owned by the cell that contains the tube axis).
        if (c.x != 0 || c.y != 0) return;
        Vector3 InTube(float z, float spread)
        {
            float ang = R() * Mathf.PI * 2f;
            float rad = Mathf.Sqrt(R()) * Mathf.Min(TunnelRadiusAt(z), PickupRadius) * spread;
            return new Vector3(Mathf.Cos(ang) * rad, Mathf.Sin(ang) * rad, z);
        }

        // nitro crystals: either a chain to fly through (roughly along the route) or a loose pile to sweep up
        if (R() < 0.45f)
        {
            float z0 = (c.z + R() * 0.5f) * CellSize;
            if (R() < 0.5f)
            {
                Vector3 a = InTube(z0, 0.65f);
                Vector3 b = InTube(z0 + 32f, 0.65f);
                b = Vector3.Lerp(a, b, 0.45f);            // keep the chain fairly straight
                b.z = z0 + 32f;
                int n = 4 + (int)(R() * 3f);
                for (int i = 0; i < n; i++)
                {
                    Vector3 p = Vector3.Lerp(a, b, i / (n - 1f));
                    if (!Blocked(p, 0f) && p.z < gatePos.z) PlacePickup(list, c, 1000 + i, crystalPrefab, p, false);
                }
            }
            else
            {
                Vector3 centre = InTube(z0 + 15f, 0.6f);
                int n = 4 + (int)(R() * 5f);
                for (int i = 0; i < n; i++)
                {
                    Vector3 off = new Vector3(R() - 0.5f, R() - 0.5f, R() - 0.5f) * 2f;
                    Vector3 p = centre + Vector3.Scale(off, new Vector3(3.2f, 3.2f, 5f));
                    if (!Blocked(p, 0f) && p.z < gatePos.z) PlacePickup(list, c, 1000 + i, crystalPrefab, p, false);
                }
            }
        }

        // rare shield / torpedo refill
        if (R() < 0.13f)
        {
            Vector3 p = InTube((c.z + R()) * CellSize, 0.65f);
            if (!Blocked(p, 0f) && p.z < gatePos.z) PlacePickup(list, c, 2000, shieldPrefab, p, true);
        }
    }

    // Would a rock of radius r at p cut into a rock already placed in this cell or the ones around it?
    // (A rock is up to 1.35 r long, so the longest half-axes are compared, with a little air between them.)
    bool Overlaps(Vector3Int c, Vector3 p, float r)
    {
        float reach = r * 1.35f + 1.5f;
        // far enough to also meet a giant (up to 45 m x 1.35) standing in a cell further away
        int k = Mathf.CeilToInt((reach + 61f) / CellSize);
        for (int x = -k; x <= k; x++)
            for (int y = -k; y <= k; y++)
                for (int z = -k; z <= k; z++)
                {
                    if (!cells.TryGetValue(new Vector3Int(c.x + x, c.y + y, c.z + z), out var list)) continue;
                    foreach (var go in list)
                    {
                        if (go == null || !go.activeSelf || !go.TryGetComponent(out Asteroid a)) continue;
                        float d = reach + a.BoundRadius;
                        if ((go.transform.position - p).sqrMagnitude < d * d) return true;
                    }
                }
        return false;
    }

    void Place(List<GameObject> list, Vector3Int c, int index, Vector3 pos, float r)
    {
        long id = Id(c, index);
        if (removed.Contains(id)) return;
        var a = TakeRock(Mathf.Abs(index * 31 + c.x + c.y * 7 + c.z * 13) % asteroidPrefabs.Length, pos);
        var go = a.gameObject;
        owner[go] = list;
        a.Init(r, false);
        a.ShowInstantly();   // field rocks appear at full size (no visible "growing")
        a.enabled = false;   // spins only once the ship comes near (SpinNearby)
        asteroids.Add(a);
        list.Add(go);
        ids[go] = id;
    }

    void PlacePickup(List<GameObject> list, Vector3Int c, int index, GameObject prefab, Vector3 pos, bool shield)
    {
        long id = Id(c, index);
        if (removed.Contains(id)) return;
        var go = Instantiate(prefab, pos, Quaternion.identity, transform);
        var p = go.GetComponent<Pickup>();
        p.shield = shield;
        pickups.Add(p);
        list.Add(go);
        ids[go] = id;
    }

    void Forget(GameObject go)
    {
        if (ids.TryGetValue(go, out long id)) { removed.Add(id); ids.Remove(go); }
    }

    // ---- placed by the tutorial (not part of the streamed cells, so they stay until destroyed / collected)

    public Asteroid SpawnRock(Vector3 pos, float r)
    {
        var go = Instantiate(asteroidPrefabs[Random.Range(0, asteroidPrefabs.Length)], pos, Random.rotation, transform);
        var a = go.GetComponent<Asteroid>();
        a.Init(r, false);
        asteroids.Add(a);
        return a;
    }

    public Pickup SpawnPickup(Vector3 pos, bool shield)
    {
        var go = Instantiate(shield ? shieldPrefab : crystalPrefab, pos, Quaternion.identity, transform);
        var p = go.GetComponent<Pickup>();
        p.shield = shield;
        pickups.Add(p);
        return p;
    }

    public EnemyFighter SpawnEnemy(Vector3 pos, Vector3 velocity, bool chase)
    {
        var go = Instantiate(enemyPrefab, pos, Quaternion.identity, transform);
        var e = go.GetComponent<EnemyFighter>();
        e.Init(velocity, chase);
        enemies.Add(e);
        return e;
    }

    public void SetGate(Vector3 pos) => gatePos = pos;

    // the edge of the playable space: a cylinder around the route, closed at both ends (no field in training)
    public const float WallRadius = MapRadius + 20f;
    public bool HasWalls => level != null && level.density > 0f;
    public float WallZMin => -MapMargin;
    public float WallZMax => gatePos.z + MapMargin;

    // near the wall (warning distance) - the HUD shows FIELD BOUNDARY
    public bool OutsideMap(Vector3 p) => HasWalls &&
        (Radial(p) > WallRadius - 40f || p.z < WallZMin + 40f || p.z > WallZMax - 40f);

    // impassable wall: pushes a point back inside and removes the outward part of its velocity (slides along it)
    public bool ClampToWalls(ref Vector3 p, ref Vector3 v)
    {
        if (!HasWalls) return false;
        bool hit = false;
        Vector2 r = new Vector2(p.x, p.y);
        float d = r.magnitude;
        if (d > WallRadius)
        {
            Vector2 n = r / d;
            p.x = n.x * WallRadius; p.y = n.y * WallRadius;
            float vOut = v.x * n.x + v.y * n.y;
            if (vOut > 0f) { v.x -= n.x * vOut; v.y -= n.y * vOut; }
            hit = true;
        }
        if (p.z < WallZMin) { p.z = WallZMin; if (v.z < 0f) v.z = 0f; hit = true; }
        if (p.z > WallZMax) { p.z = WallZMax; if (v.z > 0f) v.z = 0f; hit = true; }
        return hit;
    }

    // enemies come at you from ahead, wherever you are heading
    void SpawnEnemies()
    {
        if (level.enemyInterval <= 0f) return;
        if ((gatePos - player.transform.position).magnitude < 400f) return;
        enemyTimer -= Time.deltaTime;
        if (enemyTimer > 0f) return;
        enemyTimer = level.enemyInterval * 1.9f * Random.Range(0.7f, 1.3f);   // rarer, but they fight back
        if (enemies.Count >= MaxEnemies) return;

        int count = Random.value < 0.2f ? 2 : 1;   // sometimes a pair
        bool chase = Random.value < 0.65f;
        // they come down the route itself: a point on the line A -> B ahead of the ship's progress, in open space
        Vector3 pp = player.transform.position;
        // far ahead (550-750 m), so they are seen coming from a distance instead of popping up in your face
        float zAhead = Mathf.Clamp(pp.z + Random.Range(550f, 750f), 150f, gatePos.z + 100f);
        if (zAhead < pp.z + 350f) return;   // too close to the finish for a proper approach
        Vector3 basePos = Vector3.zero;
        bool found = false;
        for (int tries = 0; tries < 10 && !found; tries++)
        {
            Vector2 off = Random.insideUnitCircle * 70f;
            basePos = new Vector3(off.x, off.y, zAhead + Random.Range(-20f, 20f));
            found = !Physics.CheckSphere(basePos, 12f, RockMask, QueryTriggerInteraction.Ignore);
        }
        if (!found) { enemyTimer = 1f; return; }
        // head roughly towards the player (with an offset so passers cross the view instead of ramming)
        Vector3 aimAt = pp + player.Velocity * 2f + Random.insideUnitSphere * 40f;
        Vector3 v = (aimAt - basePos).normalized * level.enemySpeed * Random.Range(0.85f, 1.15f);
        Quaternion h = Quaternion.LookRotation(v.normalized);
        for (int i = 0; i < count; i++)
        {
            Vector3 off = i == 0 ? Vector3.zero : h * new Vector3((i == 1 ? -1f : 1f) * 5f, 0.5f, 6f);
            var go = Instantiate(enemyPrefab, basePos + off, Quaternion.identity, transform);
            var e = go.GetComponent<EnemyFighter>();
            e.Init(v, chase);
            enemies.Add(e);
        }
    }

    // ------------------------------------------------------------------ enemy AI and fire

    void EnemyAI()
    {
        float dt = Time.deltaTime;
        Vector3 pp = player.transform.position;
        foreach (var e in enemies)
        {
            if (e == null) continue;
            Vector3 to = pp - e.transform.position;
            float d = to.magnitude;
            // rocks come first: a TIE that sees one ahead swerves round it; otherwise it hunts
            if (!AvoidRocks(e, dt) && d > 35f) e.Steer(pp + player.Velocity * 0.5f, dt);

            e.fireCooldown -= dt;
            if (e.fireCooldown > 0f || d > 300f || d < 12f) continue;
            if (Vector3.Angle(e.velocity, to) > 16f) continue;   // only fires roughly ahead of itself
            e.fireCooldown = Random.Range(1.4f, 2.8f);
            StartCoroutine(Burst(e));
        }
    }

    // Looks ~1.5 s ahead along the TIE's path (a sphere a little wider than the fighter). If a rock is in the way,
    // turns sideways off its surface - harder the closer it is. Also probes slightly up/down/left/right of the path,
    // so a fighter skimming past an edge still gets out of the way. Returns true while dodging.
    bool AvoidRocks(EnemyFighter e, float dt)
    {
        Vector3 pos = e.transform.position;
        Vector3 dir = e.velocity.normalized;
        float look = e.velocity.magnitude * 1.5f + 15f;
        float probe = e.radius + 2.5f;
        if (!Physics.SphereCast(pos, probe, dir, out RaycastHit hit, look, RockMask, QueryTriggerInteraction.Ignore))
            return false;
        float urgency = 1f - Mathf.Clamp01(hit.distance / look);
        // sideways direction away from the rock (its surface normal without the part along our path)
        Vector3 away = Vector3.ProjectOnPlane(hit.normal, dir);
        if (away.sqrMagnitude < 1e-3f) away = Vector3.ProjectOnPlane(pos - hit.collider.bounds.center, dir);
        if (away.sqrMagnitude < 1e-3f) away = Vector3.Cross(dir, Vector3.up);
        away.Normalize();
        // prefer the side that is actually free
        if (Physics.SphereCast(pos, probe, (dir + away).normalized, out _, look * 0.7f, RockMask, QueryTriggerInteraction.Ignore))
        {
            Vector3 alt = Vector3.Cross(dir, away).normalized;
            if (!Physics.SphereCast(pos, probe, (dir + alt).normalized, out _, look * 0.7f, RockMask, QueryTriggerInteraction.Ignore)) away = alt;
            else if (!Physics.SphereCast(pos, probe, (dir - alt).normalized, out _, look * 0.7f, RockMask, QueryTriggerInteraction.Ignore)) away = -alt;
        }
        e.Avoid((dir + away * (1.2f + 3f * urgency)).normalized, urgency, dt);
        return true;
    }

    System.Collections.IEnumerator Burst(EnemyFighter e)
    {
        int shots = Random.Range(2, 4);
        for (int i = 0; i < shots; i++)
        {
            if (e == null || player == null) yield break;
            FireEnemyLaser(e);
            yield return new WaitForSeconds(0.12f);
        }
    }

    void FireEnemyLaser(EnemyFighter e)
    {
        Vector3 from = e.transform.position + e.velocity.normalized * 2f;
        Vector3 pp = player.transform.position;
        float d = (pp - from).magnitude;
        // imperfect aim: under- or over-leads the target and scatters with distance
        float t = d / EnemyLaserSpeed * Random.Range(0.2f, 1.15f);
        Vector3 aim = pp + player.Velocity * t + Random.insideUnitSphere * (1.2f + d * 0.025f);
        Vector3 v = (aim - from).normalized * EnemyLaserSpeed;
        var tr = enemyShotPool.Count > 0 ? enemyShotPool.Pop() : Instantiate(GreenLaser()).transform;
        tr.gameObject.SetActive(true);
        tr.SetPositionAndRotation(from, Quaternion.LookRotation(v));
        enemyShots.Add(new EnemyShot { t = tr, v = v, life = 2.4f });
        if (SoundManager.I && d < 180f)
            SoundManager.Play(SoundManager.I.laser, 0.25f * (1f - d / 180f) + 0.05f, Random.Range(1.25f, 1.4f));
    }

    // the player's laser prefab recoloured green (core + halo)
    GameObject GreenLaser()
    {
        if (greenLaser != null) return greenLaser;
        greenLaser = Instantiate(player.laserPrefab);
        greenLaser.name = "Enemy Laser";
        greenLaser.SetActive(false);
        DontDestroyOnLoad(greenLaser);
        foreach (var r in greenLaser.GetComponentsInChildren<Renderer>(true))
        {
            var m = new Material(r.sharedMaterial);
            if (m.HasProperty("_Color"))
            {
                // the same core / glow / halo profile, red and green swapped
                Color c = m.GetColor("_Color");
                m.SetColor("_Color", new Color(c.g * 0.8f, c.r, c.b));
            }
            r.sharedMaterial = m;
        }
        PlayerShip.AddBoltLight(greenLaser, new Color(0.3f, 1f, 0.3f));
        return greenLaser;
    }

    void UpdateEnemyShots()
    {
        float dt = Time.deltaTime;
        bool live = game.State == GameManager.GameStateKind.Playing;
        int n = player.CollisionPoints(pts, radii);
        for (int i = enemyShots.Count - 1; i >= 0; i--)
        {
            var s = enemyShots[i];
            Vector3 a = s.t.position, b = a + s.v * dt;
            s.life -= dt;
            bool done = s.life <= 0f || !live;
            if (!done)
                for (int k = 0; k < n; k++)
                    if (SegmentSphere(a, b, pts[k], radii[k] + 0.35f, out Vector3 hp))
                    {
                        Effects.HitSparks(hp, new Color(0.5f, 1f, 0.5f));
                        game.PlayerCollided(hp);
                        done = true;
                        break;
                    }
            if (!done && Physics.Linecast(a, b, out RaycastHit rh, RockMask, QueryTriggerInteraction.Ignore))
            {
                Effects.HitSparks(rh.point, new Color(0.5f, 1f, 0.5f));
                done = true;
            }
            if (done)
            {
                s.t.gameObject.SetActive(false);
                enemyShotPool.Push(s.t);
                enemyShots.RemoveAt(i);
                continue;
            }
            s.t.position = b;
            enemyShots[i] = s;
        }
    }

    // Star Destroyer turbolaser bolt moving from a to b: blows apart every rock in its way (and flies on), stops at
    // the player (true = hit the player)
    readonly RaycastHit[] boltHits = new RaycastHit[16];
    public bool TurbolaserStep(Vector3 a, Vector3 b, float radius)
    {
        if (game.State == GameManager.GameStateKind.Playing && !player.IsDestroyed)
        {
            int n = player.CollisionPoints(pts, radii);
            for (int k = 0; k < n; k++)
                if (SegmentSphere(a, b, pts[k], radii[k] + radius, out Vector3 hp))
                {
                    game.PlayerHitHard(hp);
                    return true;
                }
        }
        Vector3 d = b - a;
        float len = d.magnitude;
        if (len < 1e-3f) return false;
        int hits = Physics.SphereCastNonAlloc(a, radius, d / len, boltHits, len, RockMask, QueryTriggerInteraction.Ignore);
        for (int h = 0; h < hits; h++)
        {
            var s = RockOf(boltHits[h].collider);
            if (s == null || !s.gameObject.activeInHierarchy || !asteroids.Contains(s)) continue;
            Effects.HitSparks(boltHits[h].point, new Color(0.5f, 1f, 0.5f));
            DestroyAsteroid(s, false);
        }
        return false;
    }

    // ------------------------------------------------------------------ missiles

    // enemy closest to the nose within a cone - the missile lock candidate
    public EnemyFighter FindLockTarget(Vector3 origin, Vector3 forward, float maxAngle, float range)
    {
        EnemyFighter best = null;
        float bestAng = maxAngle;
        foreach (var e in enemies)
        {
            if (e == null) continue;
            Vector3 to = e.transform.position - origin;
            if (to.magnitude > range) continue;
            float ang = Vector3.Angle(forward, to);
            if (ang < bestAng) { bestAng = ang; best = e; }
        }
        return best;
    }

    // first thing a missile touches along a-b: fighters are destroyed, small rocks shatter, big rocks just stop it
    public bool MissileSweep(Vector3 a, Vector3 b, out Vector3 hit)
    {
        hit = b;
        for (int i = enemies.Count - 1; i >= 0; i--)
        {
            var e = enemies[i];
            if (e && SegmentSphere(a, b, e.transform.position, e.radius + 1.2f, out Vector3 p))
            {
                hit = p;
                DestroyEnemy(e, true);
                return true;
            }
        }
        Vector3 ab = b - a;
        float len = ab.magnitude;
        if (len > 1e-4f && Physics.SphereCast(a, 0.3f, ab / len, out RaycastHit rh, len, RockMask, QueryTriggerInteraction.Ignore))
        {
            hit = rh.point;
            var s = RockOf(rh.collider);
            if (s && s.radius < 6f && asteroids.Contains(s)) DestroyAsteroid(s, true);
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ cleanup

    // Removes everything (used when jumping to hyperspace at the end of a level)
    public void ClearAll()
    {
        for (int i = transform.childCount - 1; i >= 0; i--) Destroy(transform.GetChild(i).gameObject);
        asteroids.Clear();
        enemies.Clear();
        pickups.Clear();
        cells.Clear();
        detailed.Clear();
        foreach (var es in enemyShots) if (es.t) es.t.gameObject.SetActive(false);
        ids.Clear();
        queue.Clear();
        owner.Clear();
        if (pool != null) foreach (var st in pool) st.Clear();
    }

    void CleanupMoving()
    {
        Vector3 pp = player.transform.position;
        for (int i = enemies.Count - 1; i >= 0; i--)
        {
            var e = enemies[i];
            if (e == null) { enemies.RemoveAt(i); continue; }
            if ((e.transform.position - pp).magnitude > 1000f) { Destroy(e.gameObject); enemies.RemoveAt(i); }   // (they spawn up to 750 m ahead)
        }
    }

    // ------------------------------------------------------------------ collisions

    void Collisions()
    {
        int n = player.CollisionPoints(pts, radii);
        Vector3 pp = player.transform.position;
        if ((lastPickupPos - pp).sqrMagnitude > 400f) lastPickupPos = pp;   // first frame / teleport

        // ship against the rocks' real (concave) shapes. A concave mesh collider only reports the sphere touching
        // its surface, so besides the overlap the sphere is also swept along the path flown since last frame -
        // otherwise at speed the ship could skip through a thin shard between two frames.
        bool sweep = (lastShipPos - pp).sqrMagnitude < 400f;
        Vector3 moved = pp - lastShipPos;
        for (int i = 0; i < n; i++)
        {
            int hits = Physics.OverlapSphereNonAlloc(pts[i], radii[i], overlap, RockMask, QueryTriggerInteraction.Ignore);
            for (int h = 0; h < hits; h++) HitRock(RockOf(overlap[h]));
            float dist = moved.magnitude;
            if (!sweep || dist < 1e-3f) continue;
            int casts = Physics.SphereCastNonAlloc(pts[i] - moved, radii[i], moved / dist, sweepHits, dist, RockMask, QueryTriggerInteraction.Ignore);
            for (int h = 0; h < casts; h++) HitRock(RockOf(sweepHits[h].collider));
        }
        lastShipPos = pp;
        for (int k = enemies.Count - 1; k >= 0; k--)
        {
            var e = enemies[k];
            if (e == null) continue;
            Vector3 c = e.transform.position;
            // a TIE that still ends up in a rock (they steer round them - see AvoidRocks) breaks up on it
            if (Physics.CheckSphere(c, e.radius * 0.6f, RockMask, QueryTriggerInteraction.Ignore)) { DestroyEnemy(e, false); continue; }
            if (!e.flybyPlayed && (c - pp).sqrMagnitude < 25f * 25f)
            {
                e.flybyPlayed = true;
                if (SoundManager.I) SoundManager.Play(SoundManager.I.flyby, 0.5f, Random.Range(0.9f, 1.15f));
            }
            float reach = e.radius + 3f;
            if ((c - pp).sqrMagnitude > reach * reach) continue;
            for (int i = 0; i < n; i++)
            {
                float r = e.radius + radii[i];
                if ((c - pts[i]).sqrMagnitude < r * r)
                {
                    game.PlayerCollided(c);
                    DestroyEnemy(e, false);
                    break;
                }
            }
        }
        for (int k = pickups.Count - 1; k >= 0; k--)
        {
            var p = pickups[k];
            if (p == null) continue;
            // generous radius (scaled with the pickup) and tested along the whole path flown since the last
            // frame - at speed the ship used to jump over small pickups between two frames
            float r = p.radius * p.transform.lossyScale.x + 2.5f;
            if (SegmentSphere(lastPickupPos, pp, p.transform.position, r, out _))
            {
                game.PickupCollected(p.shield, p.transform.position);
                Forget(p.gameObject);
                Destroy(p.gameObject);
                pickups.RemoveAt(k);
            }
        }
        lastPickupPos = pp;
    }

    Vector3 lastPickupPos;
    Vector3 lastShipPos = new Vector3(1e6f, 1e6f, 1e6f);
    readonly RaycastHit[] sweepHits = new RaycastHit[16];
    readonly Collider[] blastHits = new Collider[64];

    void HitRock(Asteroid a)
    {
        if (a == null || !a.gameObject.activeInHierarchy || !asteroids.Contains(a)) return;
        game.PlayerCollided(a.transform.position);
        // the ship ploughs through: the rock breaks apart, the hit only costs a shield (no bounce, no stop)
        DestroyAsteroid(a, false);
    }

    void DestroyAsteroid(Asteroid a, bool byPlayer)
    {
        Shatter(a);
        if (byPlayer) game.TargetDestroyed(Mathf.RoundToInt(10 * Mathf.Min(a.radius, 8f) * Mathf.Min(a.radius, 8f) + 10));
        asteroids.Remove(a);
        ScorchMarks.Clear(a.transform);
        Forget(a.gameObject);
        // out of its cell's list too - the pooled object will live somewhere else next time
        if (owner.TryGetValue(a.gameObject, out var list)) { list.Remove(a.gameObject); owner.Remove(a.gameObject); }
        ReleaseRock(a);
    }

    // The rock simply falls apart: a handful of chunks drift slowly away from its centre with a lazy tumble
    // and fade out (shrink away). No flash, sparks or smoke.
    void Shatter(Asteroid a)
    {
        Vector3 c = a.transform.position;
        float r = a.radius;
        float scale = Mathf.Clamp(r * 0.8f, 0.8f, 6f);
        if (SoundManager.I)
            SoundManager.PlayRock(SoundManager.I.AsteroidExplosion(), Mathf.Clamp01(0.3f + scale * 0.05f),
                              Random.Range(0.92f, 1.08f) / Mathf.Pow(Mathf.Max(1f, scale * 0.6f), 0.25f));

        Effects.RockDust(c, r);   // a dust cloud that hangs in space for a while

        // more, smaller pieces: a couple of chunks and a lot of small shards
        int n = Mathf.Clamp(Mathf.RoundToInt(8 + r * 2.2f), 10, 40);   // scales with the rock's size
        for (int i = 0; i < n; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            var frag = TakeFragment();
            var go = frag.gameObject;
            go.transform.SetPositionAndRotation(c + dir * r * Random.Range(0.15f, 0.4f), Random.rotation);
            // two medium chunks and a spray of small shards
            float size = r * (i < 2 ? Random.Range(0.3f, 0.42f) : Random.Range(0.07f, 0.2f));
            go.transform.localScale = new Vector3(Random.Range(0.85f, 1.15f), Random.Range(0.75f, 1f), Random.Range(0.85f, 1.15f)) * size;
            float speed = Random.Range(1.5f, 3.5f) * Mathf.Pow(r, 0.3f) * (i < 2 ? 1f : Random.Range(1.2f, 2.2f));   // small ones fly faster
            float spin = Random.Range(4f, 12f);
            frag.Init(dir * speed, spin, Random.Range(2.5f, 3.2f));
        }
    }

    void DestroyEnemy(EnemyFighter e, bool byPlayer)
    {
        Boom(e.transform.position, 1.6f, e.velocity, false);
        if (byPlayer) { game.TargetDestroyed(150); game.EnemyKilled(); }
        enemies.Remove(e);
        Destroy(e.gameObject);
    }

    static void Boom(Vector3 pos, float scale, Vector3 drift, bool debris)
    {
        Effects.Explosion(pos, Mathf.Max(0.8f, scale), debris, drift);
        if (SoundManager.I)
            SoundManager.Play(SoundManager.I.explosion, Mathf.Clamp01(0.35f + scale * 0.15f),
                              Random.Range(0.85f, 1.1f) / Mathf.Sqrt(Mathf.Max(1f, scale * 0.6f)));
    }

    // Laser hit along segment a-b (lasers are fast, so the whole segment is tested)
    public bool LaserHit(Vector3 a, Vector3 b)
    {
        // the NEAREST rock along the bolt takes the hit (not just any rock on the line - that let bolts pass
        // through a rock and break the one behind it)
        Asteroid best = null;
        Vector3 bestP = Vector3.zero, bestN = Vector3.up;
        Vector3 ab = b - a;
        float len = ab.magnitude;
        if (len > 1e-4f && Physics.Raycast(a, ab / len, out RaycastHit hit, len, RockMask, QueryTriggerInteraction.Ignore))
        {
            best = RockOf(hit.collider);
            bestP = hit.point;
            bestN = hit.normal;
        }
        if (best != null)
        {
            Effects.HitSparks(bestP, new Color(1f, 0.32f, 0.22f));
            if (--best.health <= 0) DestroyAsteroid(best, true);
            else ScorchMarks.Add(best.transform, bestP, bestN);   // a burnt mark where the bolt struck
            return true;
        }
        for (int i = enemies.Count - 1; i >= 0; i--)
        {
            var e = enemies[i];
            if (e == null) continue;
            if (SegmentSphere(a, b, e.transform.position, e.radius, out Vector3 p))
            {
                Effects.HitSparks(p, new Color(0.6f, 1f, 0.5f));
                if (--e.health <= 0) DestroyEnemy(e, true);
                return true;
            }
        }
        return false;
    }

    // Does segment a-b pass within "fuse" metres of any target (torpedo proximity fuse)
    public bool SegmentHitsTarget(Vector3 a, Vector3 b, float fuse)
    {
        // the rocks' real (stretched) shapes first - the radius sphere misses the tips of long rocks
        Vector3 ab = b - a;
        float len = ab.magnitude;
        if (Physics.CheckSphere(b, fuse, RockMask, QueryTriggerInteraction.Ignore)) return true;
        if (len > 1e-4f && Physics.SphereCast(a, fuse, ab / len, out _, len, RockMask, QueryTriggerInteraction.Ignore)) return true;
        foreach (var e in enemies)
            if (e && SegmentSphere(a, b, e.transform.position, e.radius + fuse, out _)) return true;
        return false;
    }

    // Proton torpedo blast: destroys everything within the radius
    static AudioClip seismic;

    public void Detonate(Vector3 pos, float radius)
    {
        Effects.TorpedoBlast(pos, radius);
        // the seismic-charge boom (Resources/Audio/SeismicCharge: trimmed to the blast, quieter, muffled)
        if (seismic == null) seismic = Resources.Load<AudioClip>("Audio/SeismicCharge");
        if (SoundManager.I) { SoundManager.Play(seismic != null ? seismic : SoundManager.I.explosion, 1f, seismic != null ? 1f : 0.6f); SoundManager.DuckRocks(3.5f); }
        game.CameraShake(0.8f);
        BlastWithin(pos, radius);
        // the shockwave: a sphere of energy racing out to 7x the blast radius (~100 m) - every rock and fighter its
        // blue edge touches blows up too (a chain of explosions rolling outwards)
        StartCoroutine(Shockwave(pos, radius * 7f, 1.6f));
    }

    System.Collections.IEnumerator Shockwave(Vector3 pos, float maxRadius, float duration)
    {
        var shader = Shader.Find("Lab6/Shockwave");
        if (shader == null) yield break;
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "Shockwave";
        Destroy(go.GetComponent<Collider>());
        var r = go.GetComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        var mat = new Material(shader);
        r.sharedMaterial = mat;
        go.transform.position = pos;
        // a light that travels with the edge (the rocks around light up blue as it passes)
        var lgo = new GameObject("Shockwave Light");
        lgo.transform.position = pos;
        var light = Lab6Render.AddLight(lgo, LightType.Point);
        light.color = new Color(0.4f, 0.75f, 1f);
        light.shadows = LightShadows.None;
        float t = 0f;
        while (t < duration)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / duration);
            float ease = 1f - Mathf.Pow(1f - k, 3f);          // fast at first, slowing as it spreads
            float rad = Mathf.Lerp(1.5f, maxRadius, ease);
            go.transform.localScale = Vector3.one * rad * 2f;
            mat.SetFloat("_Radius", rad);
            float fade = 1f - Mathf.SmoothStep(0.55f, 1f, k);
            mat.SetFloat("_Fade", fade);
            light.range = rad * 1.6f;
            light.intensity = Lab6Render.Lux(30f * fade);
            BlastWithin(pos, rad);
            yield return null;
        }
        Destroy(go);
        Destroy(lgo);
        Destroy(mat);
    }


    // everything the sphere of this radius reaches is destroyed
    void BlastWithin(Vector3 pos, float radius)
    {
        // every rock whose real shape the blast touches...
        int hits = Physics.OverlapSphereNonAlloc(pos, radius, blastHits, RockMask, QueryTriggerInteraction.Ignore);
        for (int h = 0; h < hits; h++)
        {
            var s = RockOf(blastHits[h]);
            if (s && s.gameObject.activeInHierarchy && asteroids.Contains(s)) DestroyAsteroid(s, true);
        }
        // ...and, as before, any whose centre is within reach
        for (int i = asteroids.Count - 1; i >= 0; i--)
        {
            if (i >= asteroids.Count) continue;
            var s = asteroids[i];
            if (s && (s.transform.position - pos).magnitude < radius + s.radius) DestroyAsteroid(s, true);
        }
        for (int i = enemies.Count - 1; i >= 0; i--)
        {
            if (i >= enemies.Count) continue;
            var e = enemies[i];
            if (e && (e.transform.position - pos).magnitude < radius + e.radius) DestroyEnemy(e, true);
        }
    }

    // Lead (intercept) point of the enemy closest to the line of sight: where to shoot so a laser
    // (which inherits the ship's velocity) meets it. Only enemies within maxAngle of 'forward' and 500 m.
    public bool FindLead(Vector3 origin, Vector3 forward, Vector3 shipVelocity, float laserSpeed, float maxAngle, out Vector3 lead)
    {
        lead = Vector3.zero;
        float best = maxAngle;
        bool found = false;
        foreach (var e in enemies)
        {
            if (e == null) continue;
            Vector3 to = e.transform.position - origin;
            float d = to.magnitude;
            if (d > 500f || d < 3f) continue;
            Vector3 rel = e.velocity - shipVelocity;
            float t = d / laserSpeed;
            for (int i = 0; i < 3; i++) t = (to + rel * t).magnitude / laserSpeed;
            Vector3 p = e.transform.position + rel * t;
            float ang = Vector3.Angle(forward, p - origin);
            if (ang < best) { best = ang; lead = p; found = true; }
        }
        return found;
    }

    // distance to the first rock / fighter along the aim line (the four cannons converge there)
    public float AimDistance(Vector3 origin, Vector3 dir, float max)
    {
        float best = max;
        Vector3 b = origin + dir * max;
        if (Physics.Raycast(origin + dir * 2f, dir, out RaycastHit hit, max, RockMask, QueryTriggerInteraction.Ignore))
            best = Mathf.Max(5f, hit.distance + 2f);
        foreach (var e in enemies)
        {
            if (e == null) continue;
            float along = Vector3.Dot(e.transform.position - origin, dir);
            if (along < 2f || along > best) continue;
            if (SegmentSphere(origin, b, e.transform.position, e.radius + 0.5f, out _)) best = Mathf.Max(5f, along);
        }
        return best;
    }

    static bool SegmentSphere(Vector3 a, Vector3 b, Vector3 c, float r, out Vector3 point)
    {
        Vector3 ab = b - a;
        float t = Mathf.Clamp01(Vector3.Dot(c - a, ab) / Mathf.Max(1e-5f, ab.sqrMagnitude));
        point = a + ab * t;
        return (point - c).sqrMagnitude < r * r;
    }

    // Is there a target on the line of fire (within range) - the crosshair changes colour
    public IReadOnlyList<EnemyFighter> Enemies => enemies;

    public bool TargetInLine(Vector3 start, Vector3 dir, float distance)
    {
        Vector3 b = start + dir * distance;
        foreach (var e in enemies)
            if (e && SegmentSphere(start, b, e.transform.position, e.radius + 0.8f, out _)) return true;
        return distance > 1e-3f && Physics.SphereCast(start, 0.3f, dir, out _, distance, RockMask, QueryTriggerInteraction.Ignore);
    }
}
