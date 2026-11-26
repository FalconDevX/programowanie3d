using System.Collections.Generic;
using UnityEngine;

// Generates the route ahead of the player: static asteroids, enemy fighters flying at their own speed
// and pickups. Checks collisions with the player and weapon hits.
public class FieldSpawner : MonoBehaviour
{
    public GameObject[] asteroidPrefabs;
    public GameObject enemyPrefab;
    public GameObject shieldPrefab;
    public GameObject crystalPrefab;

    public const float ViewDistance = 420f;                      // how far ahead we generate
    static readonly Vector2 Corridor = new Vector2(18f, 11f);    // the asteroid field (the player is kept inside it)

    LevelDefinition level;
    PlayerShip player;
    GameManager game;
    Transform cam;

    readonly List<Asteroid> asteroids = new List<Asteroid>();
    readonly List<EnemyFighter> enemies = new List<EnemyFighter>();
    readonly List<Pickup> pickups = new List<Pickup>();

    float nextZ, nextDecorZ, nextShieldZ, nextCrystalZ, enemyTimer;
    readonly Vector3[] pts = new Vector3[4];
    readonly float[] radii = new float[4];

    public void Init(LevelDefinition def, PlayerShip p, GameManager g, Transform camera)
    {
        level = def;
        player = p;
        game = g;
        cam = camera;
        nextZ = 70f;
        nextDecorZ = -40f;
        nextShieldZ = Random.Range(350f, 550f);
        nextCrystalZ = 120f;
        enemyTimer = 5f;
        Generate();
    }

    void Update()
    {
        if (player == null) return;
        if (game.State == GameManager.GameStateKind.Countdown || game.State == GameManager.GameStateKind.Playing) Generate();
        Cleanup();
        if (game.State == GameManager.GameStateKind.Playing)
        {
            Collisions();
            SpawnEnemies();
        }
    }

    // ------------------------------------------------------------------ generation

    void Generate()
    {
        float z0 = player.Z;
        float end = level.length - 50f;

        while (nextZ < z0 + ViewDistance && nextZ < end)
        {
            float r = RandomRadius(level.minRadius, level.maxRadius);
            Vector2 xy;
            // some rocks deliberately near the corridor centre - that's where the player usually flies
            if (Random.value < 0.3f) xy = new Vector2(Random.Range(-8f, 8f), Random.Range(-5f, 5f));
            else xy = new Vector2(Random.Range(-Corridor.x, Corridor.x), Random.Range(-Corridor.y, Corridor.y));
            xy += LineAt(nextZ);
            SpawnAsteroid(new Vector3(xy.x, xy.y, nextZ), r, false);
            nextZ += 100f / (level.density * 1.6f) * Random.Range(0.35f, 1.65f);   // x1.6: the field is wider than it used to be
        }

        // big background rocks outside the corridor - for depth
        while (nextDecorZ < z0 + ViewDistance + 150f)
        {
            float ang = Random.Range(0f, Mathf.PI * 2f);
            float dist = Random.Range(30f, 95f);
            Vector2 c = LineAt(nextDecorZ);
            var pos = new Vector3(c.x + Mathf.Cos(ang) * dist, c.y + Mathf.Sin(ang) * dist * 0.6f, nextDecorZ);
            SpawnAsteroid(pos, Random.Range(3f, 4f + dist * 0.12f), true);
            nextDecorZ += Random.Range(6f, 16f);
        }

        while (nextShieldZ < z0 + ViewDistance && nextShieldZ < end)
        {
            Vector2 c = LineAt(nextShieldZ);
            SpawnPickup(shieldPrefab, new Vector3(c.x + Random.Range(-7f, 7f), c.y + Random.Range(-4f, 4f), nextShieldZ), true);
            nextShieldZ += Random.Range(500f, 750f);
        }

        // crystals in short chains (arcs to fly through)
        while (nextCrystalZ < z0 + ViewDistance && nextCrystalZ < end)
        {
            int count = Random.Range(3, 6);
            Vector2 c = LineAt(nextCrystalZ);
            Vector2 a = c + new Vector2(Random.Range(-7f, 7f), Random.Range(-4f, 4f));
            Vector2 b = c + new Vector2(Random.Range(-7f, 7f), Random.Range(-4f, 4f));
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)(count - 1);
                Vector2 xy = Vector2.Lerp(a, b, Mathf.SmoothStep(0, 1, t));
                SpawnPickup(crystalPrefab, new Vector3(xy.x, xy.y, nextCrystalZ + i * 7f), false);
            }
            nextCrystalZ += Random.Range(110f, 190f);
        }
    }

    // Centre of the asteroid field at depth z (the field is a fixed straight corridor along +Z)
    static Vector2 LineAt(float z) => Vector2.zero;

    static float RandomRadius(float a, float b)
    {
        // more small rocks than big ones
        float t = Random.value;
        return Mathf.Lerp(a, b, t * t);
    }

    void SpawnAsteroid(Vector3 pos, float r, bool decor)
    {
        // keep rocks out of pickups
        if (!decor)
            foreach (var pk in pickups)
                if (pk && (pk.transform.position - pos).sqrMagnitude < (r + 3f) * (r + 3f)) return;
        var go = Instantiate(asteroidPrefabs[Random.Range(0, asteroidPrefabs.Length)], pos, Quaternion.identity, transform);
        var a = go.GetComponent<Asteroid>();
        a.Init(r, decor);
        if (!decor) asteroids.Add(a);
    }

    void SpawnPickup(GameObject prefab, Vector3 pos, bool shield)
    {
        var go = Instantiate(prefab, pos, Quaternion.identity, transform);
        var p = go.GetComponent<Pickup>();
        p.shield = shield;
        pickups.Add(p);
    }

    void SpawnEnemies()
    {
        if (level.enemyInterval <= 0f) return;
        if (player.Z > level.length - 300f) return;
        enemyTimer -= Time.deltaTime;
        if (enemyTimer > 0f) return;
        enemyTimer = level.enemyInterval * Random.Range(0.6f, 1.4f);

        // enemies have their own speed and course: usually head-on, sometimes crossing diagonally
        float zStart = player.Z + ViewDistance + 80f;
        int count = Random.value < 0.3f ? 3 : 1;   // sometimes a flight of three
        Vector2 line = LineAt(zStart);
        Vector3 basePos = new Vector3(line.x + Random.Range(-10f, 10f), line.y + Random.Range(-5f, 5f), zStart);
        Vector3 v = new Vector3(Random.Range(-5f, 5f), Random.Range(-2f, 2f), -level.enemySpeed * Random.Range(0.85f, 1.15f));
        if (Random.value < 0.25f)
        {
            float side = Random.value < 0.5f ? -1f : 1f;
            basePos.x = line.x - side * 40f;
            v.x = side * Random.Range(10f, 16f);
        }
        for (int i = 0; i < count; i++)
        {
            Vector3 off = i == 0 ? Vector3.zero : new Vector3((i == 1 ? -1f : 1f) * 5f, 0.5f, 6f);
            var go = Instantiate(enemyPrefab, basePos + off, Quaternion.identity, transform);
            var e = go.GetComponent<EnemyFighter>();
            e.Init(v);
            enemies.Add(e);
        }
    }

    // ------------------------------------------------------------------ cleanup

    // Removes everything (used when jumping to hyperspace at the end of a level)
    public void ClearAll()
    {
        for (int i = transform.childCount - 1; i >= 0; i--) Destroy(transform.GetChild(i).gameObject);
        asteroids.Clear();
        enemies.Clear();
        pickups.Clear();
    }

    void Cleanup()
    {
        float limit = cam.position.z - 15f;
        Vector3 pp = player.transform.position;
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            var t = transform.GetChild(i);
            Vector3 q = t.position;
            // behind the camera, or far to the side after the player turned away
            if (q.z < limit || Mathf.Abs(q.x - pp.x) > 260f || Mathf.Abs(q.y - pp.y) > 200f) Destroy(t.gameObject);
        }
        asteroids.RemoveAll(a => a == null || a.transform.position.z < limit);
        enemies.RemoveAll(e => e == null || e.transform.position.z < limit);
        pickups.RemoveAll(p => p == null || p.transform.position.z < limit);
    }

    // ------------------------------------------------------------------ collisions

    void Collisions()
    {
        int n = player.CollisionPoints(pts, radii);
        float zp = player.Z;

        for (int k = asteroids.Count - 1; k >= 0; k--)
        {
            var a = asteroids[k];
            if (a == null) continue;
            Vector3 c = a.transform.position;
            if (Mathf.Abs(c.z - zp) > a.radius + 3f) continue;
            for (int i = 0; i < n; i++)
            {
                float r = a.radius + radii[i];
                if ((c - pts[i]).sqrMagnitude < r * r)
                {
                    game.PlayerCollided(c);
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
            if (!e.flybyPlayed && c.z - zp < 25f)
            {
                e.flybyPlayed = true;
                if (SoundManager.I) SoundManager.Play(SoundManager.I.flyby, 0.5f, Random.Range(0.9f, 1.15f));
            }
            if (Mathf.Abs(c.z - zp) > e.radius + 3f) continue;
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
            float r = p.radius + 1.2f;
            if ((p.transform.position - player.transform.position).sqrMagnitude < r * r)
            {
                game.PickupCollected(p.shield, p.transform.position);
                Destroy(p.gameObject);
                pickups.RemoveAt(k);
            }
        }
    }

    void DestroyAsteroid(Asteroid a, bool byPlayer)
    {
        Boom(a.transform.position, a.radius * 0.8f, Vector3.zero, true);
        if (byPlayer) game.TargetDestroyed(Mathf.RoundToInt(10 * a.radius * a.radius + 10));
        asteroids.Remove(a);
        Destroy(a.gameObject);
    }

    void DestroyEnemy(EnemyFighter e, bool byPlayer)
    {
        Boom(e.transform.position, 1.6f, e.velocity, false);
        if (byPlayer) game.TargetDestroyed(150);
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
        for (int i = asteroids.Count - 1; i >= 0; i--)
        {
            var s = asteroids[i];
            if (s == null) continue;
            if (SegmentSphere(a, b, s.transform.position, s.radius, out Vector3 p))
            {
                Effects.HitSparks(p, new Color(1f, 0.55f, 0.3f));
                if (--s.health <= 0) DestroyAsteroid(s, true);
                return true;
            }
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

    static bool SegmentSphere(Vector3 a, Vector3 b, Vector3 c, float r, out Vector3 point)
    {
        Vector3 ab = b - a;
        float t = Mathf.Clamp01(Vector3.Dot(c - a, ab) / Mathf.Max(1e-5f, ab.sqrMagnitude));
        point = a + ab * t;
        return (point - c).sqrMagnitude < r * r;
    }

    // Is there a target on the line of fire (within range) - the crosshair changes colour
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
