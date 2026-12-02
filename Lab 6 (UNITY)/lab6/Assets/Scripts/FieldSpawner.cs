using System.Collections.Generic;
using UnityEngine;

// Endless asteroid field for the race from A (start) to B (finish gate). Space is split into cubic cells;
// every cell's content (rocks of very different sizes, nitro crystals, shields) is generated deterministically
// from its coordinates, and cells are streamed in and out around the player. The ship itself is confined to an
// invisible tube along the route (see TunnelRadiusAt) - the field all around it is the illusion of open space.
// Also: enemies, collisions, weapon hits.
public class FieldSpawner : MonoBehaviour
{
    public GameObject[] asteroidPrefabs;
    public GameObject enemyPrefab;
    public GameObject shieldPrefab;
    public GameObject crystalPrefab;

    const float CellSize = 60f;
    // the populated region is a sphere pushed ahead of the ship: ~520 m in front, ~180 m behind
    // scaled by the "Asteroid view distance" setting (SHORT 0.7x ... MAX 2.1x)
    static float SpawnRadius => 350f * Settings.ViewMultiplier;
    static float LookAhead => 170f * Settings.ViewMultiplier;
    static float DespawnRadius => SpawnRadius + 50f;   // measured from the same forward-shifted centre
    const float DetailRadius = 200f;    // small rocks only exist this close to the ship (invisible further away)
    const float SmallRock = 2.5f;
    const float RockScale = 2.4f;       // all field rocks are this much bigger than the level's radii
    const float StartClear = 40f;       // empty bubble around point A
    const float GateClear = 32f;        // empty bubble around the finish gate B
    public static float ViewDistance => SpawnRadius;

    // The ship flies inside an invisible tube along +Z from A to B; the rocks outside it are just scenery.
    // Near the finish the tube narrows into a funnel that leads straight into gate B.
    public const float TunnelRadius = 380f;
    const float FunnelEndRadius = 8f;     // tube radius at the gate itself (smaller than the gate's 12 m)
    const float FunnelSlope = 0.55f;      // how fast the funnel widens with distance before the gate
    const float PickupRadius = 160f;      // pickups stay near the route's axis so they can still be found

    // switched off once the level is completed - the ship then flies on freely (hyperspace jump)
    public bool TunnelEnabled { get; set; } = true;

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
    Vector3Int lastCell = new Vector3Int(int.MinValue, 0, 0);
    Vector3 lastForward;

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
        enemyTimer = 6f;
        pool = new Stack<Asteroid>[asteroidPrefabs.Length];
        for (int i = 0; i < pool.Length; i++) pool[i] = new Stack<Asteroid>();
        Stream(int.MaxValue);   // the whole visible field is ready before the countdown ends
        Stream(int.MaxValue);
        // + about half as many spare rocks again (the field ahead as the ship flies / turns)
        if (level.density > 0f) PrewarmPool(Mathf.CeilToInt(asteroids.Count * 0.5f / Mathf.Max(1, asteroidPrefabs.Length)));
    }

    void Update()
    {
        if (player == null) return;
        bool active = game.State == GameManager.GameStateKind.Countdown || game.State == GameManager.GameStateKind.Playing;
        if (active) Stream(40);   // cells per frame - spread out, rocks come from the pool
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

    void Stream(int budget)
    {
        Vector3 fwd = player.Heading * Vector3.forward;
        Vector3 pp = player.transform.position + fwd * LookAhead;
        Vector3Int pc = CellOf(pp);
        // rebuild the queue when we move to another cell or turn noticeably
        if (pc != lastCell || Vector3.Angle(fwd, lastForward) > 12f)
        {
            lastCell = pc;
            lastForward = fwd;
            // drop far cells
            var drop = new List<Vector3Int>();
            foreach (var kv in cells)
                if ((CellCentre(kv.Key) - pp).magnitude > DespawnRadius) drop.Add(kv.Key);
            foreach (var c in drop) Unload(c);
            // queue missing cells, nearest first
            queue.Clear();
            int n = Mathf.CeilToInt(SpawnRadius / CellSize);
            for (int x = -n; x <= n; x++)
                for (int y = -n; y <= n; y++)
                    for (int z = -n; z <= n; z++)
                    {
                        var c = new Vector3Int(pc.x + x, pc.y + y, pc.z + z);
                        if (cells.ContainsKey(c)) continue;
                        if ((CellCentre(c) - pp).magnitude > SpawnRadius) continue;
                        queue.Add(c);
                    }
            queue.Sort((a, b) => (CellCentre(a) - pp).sqrMagnitude.CompareTo((CellCentre(b) - pp).sqrMagnitude));
        }
        int done = 0;
        while (queue.Count > 0 && done < budget)
        {
            var c = queue[0];
            queue.RemoveAt(0);
            if (!cells.ContainsKey(c)) { Load(c, Near(c)); done++; }
        }
        // add the small rocks to loaded cells the ship is now close to
        Vector3 ship = player.transform.position;
        Vector3Int sc = CellOf(ship);
        int m = Mathf.CeilToInt(DetailRadius / CellSize);
        for (int x = -m; x <= m && done < budget; x++)
            for (int y = -m; y <= m && done < budget; y++)
                for (int z = -m; z <= m && done < budget; z++)
                {
                    var c = new Vector3Int(sc.x + x, sc.y + y, sc.z + z);
                    if (detailed.Contains(c) || !cells.ContainsKey(c) || !Near(c)) continue;
                    LoadRocks(c, cells[c], smallOnly: true);
                    detailed.Add(c);
                    done++;
                }
    }

    bool Near(Vector3Int c) => (CellCentre(c) - player.transform.position).magnitude < DetailRadius;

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

    void Load(Vector3Int c, bool near)
    {
        var list = new List<GameObject>();
        cells[c] = list;
        if (near) detailed.Add(c);
        LoadRocks(c, list, smallOnly: false, includeSmall: near);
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
            // a giant must never plug the tube - push it sideways so it only towers next to the route
            float clear = TunnelRadius + giantR + 4f;
            float rad = Radial(giantPos);
            if (rad < clear)
            {
                Vector2 dir = rad > 0.01f ? new Vector2(giantPos.x, giantPos.y) / rad : new Vector2(R() - 0.5f, 1f).normalized;
                giantPos = new Vector3(dir.x * clear, dir.y * clear, giantPos.z);
            }
            if (Blocked(giantPos, giantR)) giantR = 0f;
            else if (!smallOnly) Place(list, c, index, giantPos, giantR);
        }
        index++;

        // rocks of every size
        // fewer but bigger rocks (bigger rocks fill the view - the count is lower so the route stays flyable)
        int count = Mathf.RoundToInt(level.density * 0.075f * Mathf.Lerp(0.5f, 1.5f, R()));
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

    void Place(List<GameObject> list, Vector3Int c, int index, Vector3 pos, float r)
    {
        long id = Id(c, index);
        if (removed.Contains(id)) return;
        var a = TakeRock(Mathf.Abs(index * 31 + c.x + c.y * 7 + c.z * 13) % asteroidPrefabs.Length, pos);
        var go = a.gameObject;
        owner[go] = list;
        a.Init(r, false);
        a.ShowInstantly();   // field rocks appear at full size (no visible "growing")
        a.SetScenery(Radial(pos) > TunnelRadius + r + 10f);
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

    // enemies come at you from ahead, wherever you are heading
    void SpawnEnemies()
    {
        if (level.enemyInterval <= 0f) return;
        if ((gatePos - player.transform.position).magnitude < 250f) return;
        enemyTimer -= Time.deltaTime;
        if (enemyTimer > 0f) return;
        enemyTimer = level.enemyInterval * 1.9f * Random.Range(0.7f, 1.3f);   // rarer, but they fight back
        if (enemies.Count >= MaxEnemies) return;

        int count = Random.value < 0.2f ? 2 : 1;   // sometimes a pair
        bool chase = Random.value < 0.65f;
        // the ship can't turn around in the tube, so enemies always arrive from ahead (straight on or at an angle)
        Vector3 pp = player.transform.position;
        Vector3 from = Vector3.Slerp(Vector3.forward, Random.onUnitSphere, Random.Range(0.1f, 0.45f)).normalized;
        if (from.z < 0.5f) from = (from + Vector3.forward).normalized;
        Vector3 basePos = pp + from * Random.Range(260f, 340f);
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
            // chase: aim a little ahead of the player, but don't ram - overshoot when very close
            if (d > 35f) e.Steer(pp + player.Velocity * 0.5f, dt);

            e.fireCooldown -= dt;
            if (e.fireCooldown > 0f || d > 300f || d < 12f) continue;
            if (Vector3.Angle(e.velocity, to) > 16f) continue;   // only fires roughly ahead of itself
            e.fireCooldown = Random.Range(1.4f, 2.8f);
            StartCoroutine(Burst(e));
        }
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
                Color c = m.GetColor("_Color");
                float k = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                m.SetColor("_Color", k > 3f ? new Color(0.6f, 8f, 0.7f) : new Color(0.12f, 1.3f, 0.15f));
            }
            r.sharedMaterial = m;
        }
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
            if (!done)
                foreach (var rock in asteroids)
                    if (rock && SegmentSphere(a, b, rock.transform.position, rock.radius, out Vector3 rp))
                    {
                        Effects.HitSparks(rp, new Color(0.5f, 1f, 0.5f));
                        done = true;
                        break;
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
        for (int i = asteroids.Count - 1; i >= 0; i--)
        {
            var s = asteroids[i];
            if (s && SegmentSphere(a, b, s.transform.position, s.radius + 0.3f, out Vector3 p))
            {
                hit = p;
                if (s.radius < 6f) DestroyAsteroid(s, true);
                return true;
            }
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
            if ((e.transform.position - pp).magnitude > DespawnRadius + 150f) { Destroy(e.gameObject); enemies.RemoveAt(i); }
        }
    }

    // ------------------------------------------------------------------ collisions

    void Collisions()
    {
        int n = player.CollisionPoints(pts, radii);
        Vector3 pp = player.transform.position;
        if ((lastPickupPos - pp).sqrMagnitude > 400f) lastPickupPos = pp;   // first frame / teleport

        for (int k = asteroids.Count - 1; k >= 0; k--)
        {
            var a = asteroids[k];
            if (a == null) continue;
            Vector3 c = a.transform.position;
            float reach = a.radius + 3f;
            if ((c - pp).sqrMagnitude > reach * reach) continue;
            for (int i = 0; i < n; i++)
            {
                float r = a.radius + radii[i];
                if ((c - pts[i]).sqrMagnitude < r * r)
                {
                    game.PlayerCollided(c);
                    // the ship ploughs through: the rock breaks apart, the hit only costs a shield (no bounce, no stop)
                    DestroyAsteroid(a, false);
                    break;
                }
            }
        }
        for (int k = enemies.Count - 1; k >= 0; k--)
        {
            var e = enemies[k];
            if (e == null) continue;
            Vector3 c = e.transform.position;
            // TIEs don't dodge rocks perfectly either
            bool crashed = false;
            foreach (var rock in asteroids)
            {
                if (rock == null) continue;
                float rr = rock.radius + e.radius * 0.8f;
                if ((rock.transform.position - c).sqrMagnitude < rr * rr) { crashed = true; break; }
            }
            if (crashed) { DestroyEnemy(e, false); continue; }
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

    void DestroyAsteroid(Asteroid a, bool byPlayer)
    {
        Shatter(a);
        if (byPlayer) game.TargetDestroyed(Mathf.RoundToInt(10 * Mathf.Min(a.radius, 8f) * Mathf.Min(a.radius, 8f) + 10));
        asteroids.Remove(a);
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
            SoundManager.Play(SoundManager.I.AsteroidExplosion(), Mathf.Clamp01(0.65f + scale * 0.1f),
                              Random.Range(0.92f, 1.08f) / Mathf.Pow(Mathf.Max(1f, scale * 0.6f), 0.25f));

        int n = Mathf.Clamp(Mathf.RoundToInt(4 + r * 0.5f), 6, 11);
        for (int i = 0; i < n; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            var frag = TakeFragment();
            var go = frag.gameObject;
            go.transform.SetPositionAndRotation(c + dir * r * Random.Range(0.15f, 0.4f), Random.rotation);
            // two or three big chunks and a spray of smaller pieces
            float size = r * (i < 3 ? Random.Range(0.42f, 0.6f) : Random.Range(0.16f, 0.36f));
            go.transform.localScale = new Vector3(Random.Range(0.85f, 1.15f), Random.Range(0.75f, 1f), Random.Range(0.85f, 1.15f)) * size;
            float speed = Random.Range(1.5f, 3.5f) * Mathf.Pow(r, 0.3f);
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
        Vector3 bestP = Vector3.zero;
        float bestD = float.MaxValue;
        for (int i = asteroids.Count - 1; i >= 0; i--)
        {
            var s = asteroids[i];
            if (s == null) continue;
            if (SegmentSphere(a, b, s.transform.position, s.HitRadius, out Vector3 p))
            {
                float d = (p - a).sqrMagnitude;
                if (d < bestD) { bestD = d; best = s; bestP = p; }
            }
        }
        if (best != null)
        {
            Effects.HitSparks(bestP, new Color(1f, 0.55f, 0.3f));
            if (--best.health <= 0) DestroyAsteroid(best, true);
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
        foreach (var s in asteroids)
            if (s && SegmentSphere(a, b, s.transform.position, s.radius + fuse, out _)) return true;
        foreach (var e in enemies)
            if (e && SegmentSphere(a, b, e.transform.position, e.radius + fuse, out _)) return true;
        return false;
    }

    // Proton torpedo blast: destroys everything within the radius
    public void Detonate(Vector3 pos, float radius)
    {
        Effects.TorpedoBlast(pos, radius);
        if (SoundManager.I) SoundManager.Play(SoundManager.I.explosion, 1f, 0.6f);
        game.CameraShake(0.8f);
        for (int i = asteroids.Count - 1; i >= 0; i--)
        {
            var s = asteroids[i];
            if (s && (s.transform.position - pos).magnitude < radius + s.radius) DestroyAsteroid(s, true);
        }
        for (int i = enemies.Count - 1; i >= 0; i--)
        {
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
        foreach (var s in asteroids)
        {
            if (s == null) continue;
            float along = Vector3.Dot(s.transform.position - origin, dir);
            if (along < 2f || along - s.HitRadius > best) continue;
            if (SegmentSphere(origin, b, s.transform.position, s.HitRadius, out _)) best = Mathf.Max(5f, along - s.HitRadius * 0.5f);
        }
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
        foreach (var s in asteroids)
            if (s && SegmentSphere(start, b, s.transform.position, s.radius + 0.3f, out _)) return true;
        return false;
    }
}
