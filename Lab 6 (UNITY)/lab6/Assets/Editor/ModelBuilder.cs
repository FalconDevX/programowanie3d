using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Builds the game's prefabs. Ships, asteroids and the torpedo come from the imported glTF models
// (Assets/Models/Imported/*.glb, imported with glTFast) - here they are scaled, centred and fitted with
// gameplay parts (cannon muzzles, engine glows, trails, cockpit). Simple effect meshes (laser, pickups,
// finish gate) are generated in code and saved to Assets/Models.
public static class ModelBuilder
{
    const string ModelDir = "Assets/Models";
    const string MatDir = "Assets/Materials";
    const string PrefabDir = "Assets/Prefabs";
    const string ImportDir = "Assets/Models/Imported";

    public class Set
    {
        public GameObject player, enemy, shield, crystal, gate, laser, torpedo;
        public GameObject[] planets;
        public GameObject[] asteroids;
        public Material sparkMaterial, debrisMaterial;
        public Mesh debrisMesh;
    }

    public static Set BuildAll()
    {
        Directory.CreateDirectory(ModelDir);
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory(PrefabDir);
        var s = new Set();
        s.sparkMaterial = Glow("Spark", Color.white, Texture("Assets/Art/UI/Spark.png"));
        s.asteroids = Asteroids(out s.debrisMesh, out s.debrisMaterial);
        s.laser = Laser();
        s.torpedo = Torpedo();
        s.player = PlayerShip();
        s.enemy = Enemy();
        s.shield = PickupPrefab("PickupShield", new Color(0.3f, 1f, 0.45f), 1f);
        s.crystal = PickupPrefab("PickupCrystal", new Color(0.3f, 0.8f, 1f), 0.6f);
        s.gate = FinishGate();
        s.planets = Planets();
        StarDestroyer();
        return s;
    }

    // ------------------------------------------------------------------ materials and textures

    public static Texture2D Texture(string path, bool normalMap = false)
    {
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        bool changed = false;
        var type = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
        bool spark = path.Contains("Spark");
        if (!spark && ti.textureType != type) { ti.textureType = type; changed = true; }
        if (spark && !ti.alphaIsTransparency) { ti.alphaIsTransparency = true; ti.wrapMode = TextureWrapMode.Clamp; changed = true; }
        if (!spark && ti.wrapMode != TextureWrapMode.Repeat) { ti.wrapMode = TextureWrapMode.Repeat; changed = true; }
        if (changed) ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material LoadOrCreate(string name, Shader sh)
    {
        string path = $"{MatDir}/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(sh);
            AssetDatabase.CreateAsset(m, path);
        }
        m.shader = sh;
        return m;
    }

    public static Material Lit(string name, Color color, float smoothness, float metallic, Texture2D tex = null, Color? emission = null)
    {
        var m = LoadOrCreate(name, Shader.Find("Universal Render Pipeline/Lit"));
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Metallic", metallic);
        m.SetTexture("_BaseMap", tex);
        if (emission.HasValue)
        {
            m.SetColor("_EmissionColor", emission.Value);
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        else m.DisableKeyword("_EMISSION");
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    public static Material Glow(string name, Color hdr, Texture2D tex = null, float fresnel = 0f)
    {
        var m = LoadOrCreate(name, Shader.Find("Lab6/Glow"));
        m.SetColor("_Color", hdr);
        m.SetTexture("_MainTex", tex);
        m.SetFloat("_Fresnel", fresnel);
        EditorUtility.SetDirty(m);
        return m;
    }

    // torpedo exhaust: world-space puffs that stay behind and spread, drift and fade - a long, ragged tail
    static void TorpedoExhaust(Transform parent, Material mat)
    {
        var go = new GameObject("Exhaust");
        go.transform.SetParent(parent, false);
        go.transform.localRotation = Quaternion.LookRotation(Vector3.back);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.9f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1f, 4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.35f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.8f, 0.9f, 1f, 0.9f), new Color(0.35f, 0.55f, 1f, 0.6f));
        main.maxParticles = 160;
        var em = ps.emission;
        em.rateOverDistance = 9f;
        em.rateOverTime = 40f;
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Cone;
        sh.angle = 12f;
        sh.radius = 0.04f;
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(1f, 2.4f)));
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(new Color(0.9f, 0.95f, 1f), 0f), new GradientColorKey(new Color(0.3f, 0.5f, 1f), 0.4f), new GradientColorKey(new Color(0.15f, 0.2f, 0.5f), 1f) },
                  new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.45f, 0.4f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 1.4f;
        noise.frequency = 1.5f;
        noise.scrollSpeed = 1.2f;
        noise.octaveCount = 2;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
    }

    // engine exhaust: a stream of small, short-lived soft puffs pushed straight back out of the nozzle, each with
    // its own size, spin and brightness - an irregular, flickering flame instead of a clean geometric cone
    static ParticleSystem Exhaust(string name, Transform parent, Vector3 pos, float nozzle, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.LookRotation(Vector3.back);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        // world space + most of the ship's own velocity inherited: the flame follows the ship, but in a turn the
        // older puffs keep their old heading for a moment, so the exhaust bends and trails behind the manoeuvre
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.emitterVelocityMode = ParticleSystemEmitterVelocityMode.Transform;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.05f, 0.16f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 7f);
        main.startSize = new ParticleSystem.MinMaxCurve(nozzle * 0.5f, nozzle * 1.7f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.75f, 0.65f, 0.9f), new Color(1f, 0.45f, 0.3f, 0.6f));
        main.maxParticles = 90;
        main.playOnAwake = true;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        var em = ps.emission;
        em.rateOverTime = 220f;
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Cone;
        sh.angle = 9f;
        sh.radius = nozzle * 0.3f;
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.8f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.3f)));
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.9f, 0.85f), 0f), new GradientColorKey(new Color(1f, 0.45f, 0.25f), 0.45f), new GradientColorKey(new Color(0.8f, 0.2f, 0.12f), 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.6f, 0.5f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var inherit = ps.inheritVelocity;
        inherit.enabled = true;
        inherit.mode = ParticleSystemInheritVelocityMode.Initial;
        inherit.curveMultiplier = 0.88f;
        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.8f;
        noise.frequency = 4f;
        noise.scrollSpeed = 3f;
        noise.octaveCount = 2;
        var spin = ps.rotationOverLifetime;
        spin.enabled = true;
        spin.z = new ParticleSystem.MinMaxCurve(-6f, 6f);
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return ps;
    }

    // effect sprite: clamped, no compression artefacts in the glow
    static Texture2D FxTex(string path)
    {
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        if (ti != null && (ti.wrapMode != TextureWrapMode.Clamp || ti.textureCompression != TextureImporterCompression.Uncompressed))
        {
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Mesh SaveMesh(Mesh mesh, string name)
    {
        string path = $"{ModelDir}/{name}.asset";
        var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        mesh.name = name;
        if (old != null)
        {
            EditorUtility.CopySerialized(mesh, old);
            EditorUtility.SetDirty(old);
            Object.DestroyImmediate(mesh);
            return old;
        }
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    static GameObject SavePrefab(GameObject go, string name)
    {
        var p = PrefabUtility.SaveAsPrefabAsset(go, $"{PrefabDir}/{name}.prefab");
        Object.DestroyImmediate(go);
        return p;
    }

    // ------------------------------------------------------------------ imported models

    static GameObject Imported(string file)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>($"{ImportDir}/{file}.glb");
        if (go == null) throw new System.Exception($"Missing imported model {file}.glb (is the glTFast package installed?)");
        return go;
    }

    static GameObject SpawnUnpacked(GameObject source)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(source);
        if (go == null) go = Object.Instantiate(source);
        else PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        return go;
    }

    static Bounds WorldBounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        var b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    // Places an imported model under "parent" (which must sit at the origin): rotated, scaled so that the chosen
    // dimension (axis 0/1/2, or -1 = largest) equals "size", and centred on the parent.
    static Transform Fit(GameObject source, Transform parent, string name, Vector3 euler, float size, int axis)
    {
        var holder = new GameObject(name).transform;
        holder.SetParent(parent, false);
        var m = SpawnUnpacked(source);
        m.name = source.name;
        m.transform.SetParent(holder, false);
        m.transform.localPosition = Vector3.zero;
        // keep the model's own root rotation (glTF exports often store the axis conversion there)
        m.transform.localRotation = Quaternion.Euler(euler) * source.transform.localRotation;
        m.transform.localScale = Vector3.one;
        var b = WorldBounds(m);
        float dim = axis < 0 ? Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) : b.size[axis];
        m.transform.localScale = Vector3.one * (size / dim);
        b = WorldBounds(m);
        m.transform.position -= b.center - holder.position;
        return holder;
    }

    static GameObject Part(string name, Transform parent, Mesh mesh, Material mat, Vector3 pos, Vector3 euler, Vector3 scale)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.Euler(euler);
        go.transform.localScale = scale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    static Mesh BuiltIn(PrimitiveType type)
    {
        var tmp = GameObject.CreatePrimitive(type);
        var m = tmp.GetComponent<MeshFilter>().sharedMesh;
        Object.DestroyImmediate(tmp);
        return m;
    }

    static TrailRenderer Trail(GameObject go, Material mat, float time, float width, Color head, Color tail)
    {
        var t = go.AddComponent<TrailRenderer>();
        t.time = time;
        t.minVertexDistance = 0.2f;
        t.widthMultiplier = width;
        t.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
        t.sharedMaterial = mat;
        t.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(head, 0f), new GradientColorKey(tail, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        t.colorGradient = g;
        return t;
    }

    // ------------------------------------------------------------------ player starfighter (X-wing model)

    static GameObject PlayerShip()
    {
        var trailMat = Glow("Player_Trail", new Color(2.5f, 0.8f, 0.5f));
        var sphere = BuiltIn(PrimitiveType.Sphere);

        var root = new GameObject("PlayerShip");
        var pivot = new GameObject("Pivot").transform;
        pivot.SetParent(root.transform, false);
        var visual = Fit(Imported("XWing"), pivot, "Visual", Vector3.zero, 3.6f, 2);   // nose along +Z, 3.6 m long
        var b = WorldBounds(visual.gameObject);
        float w = b.size.x, h = b.size.y, L = b.size.z, zMin = -L / 2f;

        // engines: the four nozzle faces measured on the model (rear end, x = +-12.6 % of the span,
        // y = +-29.4 % of the height, nozzle radius ~1.9 % of the length). Each one: a glowing nozzle disc
        // (white-hot centre, pink-orange body), a soft halo and a short exhaust plume (two crossed quads).
        var quad = BuiltIn(PrimitiveType.Quad);
        var coreMat = Glow("Player_EngineCore", new Color(5f, 2.6f, 2.1f), FxTex("Assets/Art/FX/EngineNozzle.png"));
        var haloMat = Glow("Player_EngineHalo", new Color(1.6f, 0.55f, 0.32f), FxTex("Assets/Art/FX/EngineHalo.png"));
        var exhaustMat = Glow("Player_EngineExhaust", new Color(1.4f, 0.5f, 0.3f), FxTex("Assets/Art/FX/EngineHalo.png"));
        var exhausts = new List<ParticleSystem>();
        float nozzle = 0.019f * L * 2f;
        var trails = new List<TrailRenderer>();
        var cores = new List<Renderer>();
        var halos = new List<Renderer>();
        foreach (int sx in new[] { 1, -1 })
            foreach (int sy in new[] { 1, -1 })
            {
                string id = $"{(sx > 0 ? "R" : "L")}{(sy > 0 ? "U" : "D")}";
                var e = new Vector3(sx * 0.126f * w, sy * 0.294f * h, zMin);
                var core = Part("EngineCore " + id, visual, quad, coreMat, e + new Vector3(0f, 0f, -0.01f), Vector3.zero, Vector3.one * nozzle * 0.95f);
                cores.Add(core.GetComponent<Renderer>());
                var halo = Part("EngineHalo " + id, visual, quad, haloMat, e + new Vector3(0f, 0f, -0.05f), Vector3.zero, Vector3.one * nozzle * 3.6f);
                halos.Add(halo.GetComponent<Renderer>());
                exhausts.Add(Exhaust("EngineExhaust " + id, visual, e + new Vector3(0f, 0f, -0.02f), nozzle, exhaustMat));
                // (no trail renderers any more - the particle exhaust is the flame)
            }
        var fx = visual.gameObject.AddComponent<EngineFX>();
        fx.cores = cores.ToArray();
        fx.halos = halos.ToArray();
        fx.exhaust = exhausts.ToArray();
        var lightGo = new GameObject("Engine Light");
        lightGo.transform.SetParent(visual, false);
        lightGo.transform.localPosition = new Vector3(0f, 0f, zMin - 0.6f);
        var el = lightGo.AddComponent<Light>();
        el.type = LightType.Point;
        el.color = new Color(1f, 0.55f, 0.35f);
        el.range = 5f;
        el.intensity = 1.6f;
        el.shadows = LightShadows.None;
        fx.engineLight = el;

        // cannon muzzles at the wing tips
        var cannons = new Transform[4];
        int n = 0;
        foreach (int sx in new[] { 1, -1 })
            foreach (int sy in new[] { 1, -1 })
            {
                var c = new GameObject($"Cannon {(sx > 0 ? "R" : "L")}{(sy > 0 ? "U" : "D")}").transform;
                c.SetParent(visual, false);
                // muzzles of the four wing-tip laser cannons, measured on the model (span 44.3 %, height
                // +-42.5 %, barrel tips 60 % of the length from the tail)
                c.localPosition = new Vector3(sx * 0.443f * w, sy * 0.425f * h, zMin + 0.60f * L);
                cannons[n++] = c;
            }
        // order: 0 RU, 1 RD, 2 LU, 3 LD -> pairs (0,3) and (1,2) are diagonally opposite
        var ship = root.AddComponent<global::PlayerShip>();
        ship.pivot = pivot;
        ship.visual = visual.gameObject;
        ship.cannons = cannons;
        ship.trails = trails.ToArray();
        ship.laserPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabDir}/Laser.prefab");
        ship.torpedoPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabDir}/Torpedo.prefab");

        // cockpit (first-person view) - pilot's eye inside the canopy
        var cockpitPrefab = CockpitBuilder.BuildCockpit();
        if (cockpitPrefab != null)
        {
            var k = (GameObject)PrefabUtility.InstantiatePrefab(cockpitPrefab, pivot);
            k.transform.localPosition = new Vector3(0f, 0.2f * h, -0.11f * L);
            k.transform.localRotation = Quaternion.identity;
            k.SetActive(false);
            ship.cockpit = k.GetComponent<Cockpit>();
        }

        var a = root.AddComponent<AudioSource>();
        a.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Engine.wav");
        a.loop = true;
        a.playOnAwake = false;
        a.spatialBlend = 0f;
        a.volume = 0.3f;

        return SavePrefab(root, "PlayerShip");
    }

    // ------------------------------------------------------------------ enemy fighter (TIE model)

    static GameObject Enemy()
    {
        var root = new GameObject("EnemyFighter");
        // the imported model's cockpit window faces -Z; turn it so it flies along +Z (its velocity direction)
        Fit(Imported("TieFighter"), root.transform, "Visual", new Vector3(0f, 180f, 0f), 3.6f, -1);
        var glow = Glow("Enemy_EngineGlow", new Color(1.2f, 3.5f, 1.2f), Texture("Assets/Art/UI/Spark.png"));
        Part("EngineGlow", root.transform, BuiltIn(PrimitiveType.Sphere), glow, new Vector3(0f, 0f, -0.75f), Vector3.zero, new Vector3(0.5f, 0.5f, 0.2f));
        var e = root.AddComponent<EnemyFighter>();
        e.radius = 1.7f;
        return SavePrefab(root, "EnemyFighter");
    }

    // ------------------------------------------------------------------ asteroids (imported asteroid pack)

    const string RockDir = "Assets/Models/Asteroids2";

    static GameObject[] Asteroids(out Mesh debrisMesh, out Material debrisMaterial)
    {
        if (File.Exists($"{RockDir}/Rock1.obj")) return HighDetailRocks(out debrisMesh, out debrisMaterial);
        var src = SpawnUnpacked(Imported("Asteroids"));
        var renderers = src.GetComponentsInChildren<MeshRenderer>();
        var list = new List<GameObject>();
        debrisMesh = null;
        debrisMaterial = null;
        float smallest = float.MaxValue;
        foreach (var r in renderers)
        {
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            var mesh = mf.sharedMesh;
            var root = new GameObject("Asteroid" + (list.Count + 1));
            var child = new GameObject("Mesh");
            child.transform.SetParent(root.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>().sharedMaterials = r.sharedMaterials;
            // normalise to radius 1 around the pivot
            var mb = mesh.bounds;
            float s = 2f / Mathf.Max(mb.size.x, Mathf.Max(mb.size.y, mb.size.z));
            child.transform.localScale = Vector3.one * s;
            child.transform.localPosition = -mb.center * s;
            root.AddComponent<Asteroid>();
            list.Add(SavePrefab(root, root.name));
            float vol = mb.size.x * mb.size.y * mb.size.z;
            if (vol < smallest) { smallest = vol; debrisMesh = mesh; debrisMaterial = r.sharedMaterial; }
        }
        Object.DestroyImmediate(src);
        return list.ToArray();
    }

    // High-detail asteroid pack (Assets/Models/Asteroids2): 6 scanned-looking OBJ files, each with its own
    // 1K albedo + normal map. Every source OBJ is really a CLUSTER of 2-12 separate rocks around an empty centre,
    // so they were split (Asteroids2/Split/RockI_J.obj + _LOD1/_LOD2, and _COL = convex hull of the piece):
    // one prefab = one rock, so its radius / collider / shots match what is seen. Stale prefabs are deleted.
    const string SplitDir = RockDir + "/Split";

    static GameObject[] HighDetailRocks(out Mesh debrisMesh, out Material debrisMaterial)
    {
        var list = new List<GameObject>();
        debrisMesh = null;
        debrisMaterial = null;
        for (int i = 1; File.Exists($"{RockDir}/Rock{i}.obj"); i++)
        for (int j = 1; i != 1 && File.Exists($"{SplitDir}/Rock{i}_{j}.obj"); j++)   // Rock1 pieces are hollow shell fragments - skipped
        {
            string piece = $"{SplitDir}/Rock{i}_{j}";
            Mesh mesh = RockMesh($"{piece}.obj");
            if (mesh == null) continue;
            // lower-detail versions (Blender-decimated) and the collision hull
            Mesh lod1 = RockMesh($"{piece}_LOD1.obj") ?? mesh;
            Mesh lod2 = RockMesh($"{piece}_LOD2.obj") ?? lod1;
            Mesh hull = RockMesh($"{piece}_COL.obj") ?? lod1;

            var albedo = RockTex($"{RockDir}/Rock{i}_Albedo.png", false);
            var normal = RockTex($"{RockDir}/Rock{i}_Normal.png", true);
            var mat = Lit("Asteroid_Rock" + i, new Color(0.86f, 0.83f, 0.8f), 0.1f, 0f, albedo);
            mat.SetTexture("_BumpMap", normal);
            mat.SetFloat("_BumpScale", 1.15f);
            mat.EnableKeyword("_NORMALMAP");
            mat.enableInstancing = true;
            // scanned meshes are not perfectly watertight - render both sides so a gap never shows the sky through a rock
            mat.SetFloat("_Cull", 0f);
            mat.doubleSidedGI = true;
            EditorUtility.SetDirty(mat);

            var root = new GameObject("Asteroid" + (list.Count + 1));
            var mb = mesh.bounds;
            float s = 2f / Mathf.Max(mb.size.x, Mathf.Max(mb.size.y, mb.size.z));
            GameObject Child(string name)
            {
                var child = new GameObject(name);
                child.transform.SetParent(root.transform, false);
                child.transform.localScale = Vector3.one * s;
                child.transform.localPosition = -mb.center * s;
                return child;
            }
            Renderer Lod(string name, Mesh m, bool shadows)
            {
                var child = Child(name);
                child.AddComponent<MeshFilter>().sharedMesh = m;
                var r = child.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
                return r;
            }
            var r0 = Lod("Mesh", mesh, true);
            var r1 = Lod("LOD1", lod1, false);   // only the close-up mesh casts shadows
            var r2 = Lod("LOD2", lod2, false);
            // the rock's real shape for shots and collisions: convex hull of the single rock (closed, so overlap
            // tests also catch a ship already inside it), own layer
            var colGo = Child("Collider");
            var col = colGo.AddComponent<MeshCollider>();
            col.sharedMesh = hull;
            col.convex = true;
            colGo.layer = FieldSpawnerRockLayer;
            // full detail only close up / big on screen, simplified further out, crude + no shadows far away
            var group = root.AddComponent<LODGroup>();
            group.SetLODs(new[] { new LOD(0.10f, new[] { r0 }), new LOD(0.025f, new[] { r1 }), new LOD(0.0015f, new[] { r2 }) });
            group.fadeMode = LODFadeMode.None;
            group.RecalculateBounds();
            root.AddComponent<Asteroid>();
            list.Add(SavePrefab(root, root.name));
            if (debrisMesh == null) { debrisMesh = lod2; debrisMaterial = mat; }
        }
        for (int i = list.Count + 1; i <= 80; i++) AssetDatabase.DeleteAsset($"{PrefabDir}/Asteroid{i}.prefab");
        return list.ToArray();
    }

    const int FieldSpawnerRockLayer = 29;   // = FieldSpawner.RockLayer

    static Mesh RockMesh(string path)
    {
        var mi = AssetImporter.GetAtPath(path) as ModelImporter;
        if (mi == null) return null;
        bool collider = path.Contains("_COL");    // stretched rocks need run-time collider cooking -> readable
        if (mi.materialImportMode != ModelImporterMaterialImportMode.None || mi.importNormals != ModelImporterNormals.Import || mi.isReadable != collider)
        {
            mi.isReadable = collider;
            mi.materialImportMode = ModelImporterMaterialImportMode.None;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importAnimation = false;
            mi.SaveAndReimport();
        }
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
            if (o is Mesh m) return m;
        return null;
    }

    static Texture2D RockTex(string path, bool normal)
    {
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        if (ti.textureType != type || ti.anisoLevel != 8 || ti.alphaSource != TextureImporterAlphaSource.None)
        {
            ti.textureType = type;
            ti.alphaSource = TextureImporterAlphaSource.None;
            ti.anisoLevel = 8;
            ti.maxTextureSize = 1024;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            ti.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // ------------------------------------------------------------------ capital ship (backdrop)

    // Imperial-class destroyer from the user's own Blender scene (decimated: 158k / 43k faces). Saved into
    // Resources so the level can load it by name. Normalised: length 1 along +Z (nose forward), centred.
    const string SdDir = "Assets/Models/StarDestroyer";

    static void StarDestroyer()
    {
        Mesh FbxMesh(string file)
        {
            string path = $"{SdDir}/{file}.fbx";
            var mi = AssetImporter.GetAtPath(path) as ModelImporter;
            if (mi == null) return null;
            bool readable = file.EndsWith("_LOD1");   // the game places window lights on this mesh's surface
            if (mi.materialImportMode != ModelImporterMaterialImportMode.None || mi.importAnimation || mi.importCameras || mi.importLights || mi.isReadable != readable)
            {
                mi.isReadable = readable;
                mi.materialImportMode = ModelImporterMaterialImportMode.None;
                mi.importAnimation = false; mi.importCameras = false; mi.importLights = false;
                mi.importNormals = ModelImporterNormals.Import;
                mi.indexFormat = ModelImporterIndexFormat.UInt32;
                mi.SaveAndReimport();
            }
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path)) if (o is Mesh m) return m;
            return null;
        }
        Mesh hi = FbxMesh("StarDestroyer"), lo = FbxMesh("StarDestroyer_LOD1");
        if (hi == null) { Debug.LogWarning("[Lab6] Star Destroyer model missing"); return; }
        if (lo == null) lo = hi;

        Texture2D Tex(string f, bool normal, bool srgb = true)
        {
            string path = $"{SdDir}/{f}.png";
            var ti = (TextureImporter)AssetImporter.GetAtPath(path);
            var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (ti.textureType != type || ti.anisoLevel != 8 || ti.sRGBTexture != srgb)
            {
                ti.textureType = type; ti.sRGBTexture = srgb; ti.anisoLevel = 8;
                ti.maxTextureSize = 2048; ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.mipmapFilter = TextureImporterMipFilter.KaiserFilter;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
        var mat = Lit("StarDestroyer", new Color(1f, 1f, 1.03f), 0.45f, 0.3f, Tex("SD_Albedo", false));
        mat.SetTexture("_BumpMap", Tex("SD_Normal", true));
        mat.SetFloat("_BumpScale", 1.6f);
        // fine plating detail on top (the height map, tiled 6x, x2 multiply) - the hull no longer looks flat close up
        mat.SetTexture("_DetailAlbedoMap", Tex("SD_Detail", false, false));
        mat.SetTextureScale("_DetailAlbedoMap", Vector2.one * 6f);
        mat.SetFloat("_DetailAlbedoMapScale", 1f);
        mat.EnableKeyword("_DETAIL_MULX2");
        mat.EnableKeyword("_NORMALMAP");
        mat.SetTexture("_MetallicGlossMap", Tex("SD_MetalSmooth", false, false));
        mat.EnableKeyword("_METALLICSPECGLOSSMAP");
        mat.SetFloat("_Smoothness", 0.8f);
        // the albedo tiles the hull plating - use it as a detail-sized pattern on the huge hull
        mat.mainTextureScale = Vector2.one;
        EditorUtility.SetDirty(mat);

        // orientation: long axis -> Z, the narrow end (the nose) -> +Z
        var b = hi.bounds;
        var v = hi.vertices;
        int ax = b.size.x > b.size.y ? (b.size.x > b.size.z ? 0 : 2) : (b.size.y > b.size.z ? 1 : 2);
        float lo0 = b.min[ax], len = b.size[ax];
        int side = ax == 0 ? 2 : 0;
        float wMin0 = float.MaxValue, wMax0 = float.MinValue, wMin1 = float.MaxValue, wMax1 = float.MinValue;
        foreach (var p in v)
        {
            float t = (p[ax] - lo0) / len;
            if (t < 0.1f) { wMin0 = Mathf.Min(wMin0, p[side]); wMax0 = Mathf.Max(wMax0, p[side]); }
            else if (t > 0.9f) { wMin1 = Mathf.Min(wMin1, p[side]); wMax1 = Mathf.Max(wMax1, p[side]); }
        }
        bool noseAtMin = (wMax0 - wMin0) < (wMax1 - wMin1);
        Vector3 axis = Vector3.zero; axis[ax] = noseAtMin ? -1f : 1f;   // nose direction in mesh space
        // the thinnest axis is "up" (the wedge's height)
        int up = 0; for (int i = 1; i < 3; i++) if (i != ax && (up == ax || b.size[i] < b.size[up])) up = i;
        if (up == ax) up = (ax + 1) % 3;
        Vector3 upV = Vector3.zero; upV[up] = 1f;
        // the hull's dome / bridge tower sits on the "top": more volume above the centre than below
        float above = 0f, below = 0f;
        foreach (var p in v) { if (p[up] > b.center[up]) above += p[up] - b.center[up]; else below += b.center[up] - p[up]; }
        if (above < below) upV = -upV;
        Quaternion rot = Quaternion.Inverse(Quaternion.LookRotation(axis, upV));

        var root = new GameObject("StarDestroyer");
        Renderer Part(string name, Mesh m, bool shadows)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            go.transform.localRotation = rot;
            go.transform.localScale = Vector3.one / len;
            go.transform.localPosition = rot * (-b.center / len);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            return r;
        }
        var r0 = Part("Hull", hi, true);
        var r1 = Part("Hull LOD1", lo, false);
        var g = root.AddComponent<LODGroup>();
        g.SetLODs(new[] { new LOD(0.35f, new[] { r0 }), new LOD(0.0005f, new[] { r1 }) });
        g.RecalculateBounds();
        Directory.CreateDirectory("Assets/Resources");
        PrefabUtility.SaveAsPrefabAsset(root, "Assets/Resources/Lab6_StarDestroyer.prefab");
        Object.DestroyImmediate(root);
    }

    // ------------------------------------------------------------------ weapons

    [MenuItem("Lab6/Rebuild Laser Prefab")]
    public static GameObject Laser()
    {
        // A soft bolt instead of glowing boxes: three crossed quads around the flight axis (it looks round from
        // any angle) with a texture that is brightest along the centre line, falls off smoothly to the sides and
        // fades out at both ends - short at the nose, long at the tail. A thin, nearly white-hot core inside
        // a wider red glow; Bloom does the rest.
        var root = new GameObject("Laser");
        var quad = BuiltIn(PrimitiveType.Quad);
        var bolt = FxTex("Assets/Art/FX/LaserBolt.png");
        // three layers: a thin white-hot core with a pink edge, a saturated red glow around it and a wide, faint
        // red bloom halo (blaster bolts read as red light, not as a red stick)
        var core = Glow("Laser", new Color(16f, 4.2f, 3.6f), bolt);
        var glow = Glow("LaserGlow", new Color(5f, 0.35f, 0.22f), bolt);
        var halo = Glow("LaserHalo", new Color(1.1f, 0.05f, 0.03f), bolt);
        for (int i = 0; i < 3; i++)
        {
            var rot = (Quaternion.Euler(0f, 0f, i * 60f) * Quaternion.Euler(90f, 0f, 0f)).eulerAngles;   // quad's +Y = flight direction
            Part("Beam", root.transform, quad, core, Vector3.zero, rot, new Vector3(0.11f, 3.4f, 1f));
            Part("Glow", root.transform, quad, glow, new Vector3(0f, 0f, -0.15f), rot, new Vector3(0.42f, 3.9f, 1f));
            Part("Halo", root.transform, quad, halo, new Vector3(0f, 0f, -0.3f), rot, new Vector3(1.5f, 5.2f, 1f));
        }
        return SavePrefab(root, "Laser");
    }

    static GameObject Torpedo()
    {
        // a small steel-grey torpedo; only its exhaust is blue: a hot core at the tail, a long thin
        // trail and a ragged stream of glowing puffs left behind in space
        var root = new GameObject("Torpedo");
        // the imported torpedo's tip points to +Y - rotate it to +Z
        var vis = Fit(Imported("Torpedo"), root.transform, "Visual", new Vector3(90f, 0f, 0f), 0.55f, -1);
        var steel = Lit("Torpedo_Steel", new Color(0.52f, 0.54f, 0.57f), 0.62f, 0.85f);
        foreach (var r in vis.GetComponentsInChildren<MeshRenderer>())
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = steel;
            r.sharedMaterials = mats;
        }
        var glow = Glow("Torpedo_Glow", new Color(2.5f, 4.5f, 9f), FxTex("Assets/Art/FX/EngineHalo.png"));
        var core = Part("Glow", root.transform, BuiltIn(PrimitiveType.Quad), glow, new Vector3(0f, 0f, -0.3f), Vector3.zero, Vector3.one * 0.42f);
        core.AddComponent<FaceCamera>().offset = 0f;
        var tail = new GameObject("Tail").transform;
        tail.SetParent(root.transform, false);
        tail.localPosition = new Vector3(0f, 0f, -0.32f);
        Trail(tail.gameObject, Glow("Torpedo_Trail", new Color(0.5f, 1.2f, 3f)), 0.9f, 0.16f, Color.white, new Color(0.15f, 0.35f, 1f));
        TorpedoExhaust(tail, Glow("Torpedo_Exhaust", new Color(0.7f, 1.4f, 3.2f), FxTex("Assets/Art/FX/EngineHalo.png")));
        return SavePrefab(root, "Torpedo");
    }

    // ------------------------------------------------------------------ generated effect meshes

    // Flat-shaded mesh builder (every triangle has its own vertices)
    class MeshBuilder
    {
        public readonly List<Vector3> v = new List<Vector3>();
        public readonly List<Vector2> uv = new List<Vector2>();
        public readonly List<int> t = new List<int>();

        public void Triangle(Vector3 a, Vector3 b, Vector3 c)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c);
            uv.Add(new Vector2(a.x, a.y)); uv.Add(new Vector2(b.x, b.y)); uv.Add(new Vector2(c.x, c.y));
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Triangle(a, b, c);
            Triangle(a, c, d);
        }

        // flips triangles whose normal does not point away from the given reference point
        public MeshBuilder Orient(System.Func<Vector3, Vector3> centre)
        {
            for (int i = 0; i < t.Count; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a);
                Vector3 m = (a + b + c) / 3f;
                if (Vector3.Dot(n, m - centre(m)) < 0f) (t[i + 1], t[i + 2]) = (t[i + 2], t[i + 1]);
            }
            return this;
        }

        public Mesh Build()
        {
            var m = new Mesh();
            m.SetVertices(v);
            m.SetUVs(0, uv);
            m.SetTriangles(t, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }

    static Mesh Torus(float R, float r, int seg, int sides)
    {
        var b = new MeshBuilder();
        Vector3 P(int i, int j)
        {
            float u = i * Mathf.PI * 2f / seg, w = j * Mathf.PI * 2f / sides;
            float rr = R + r * Mathf.Cos(w);
            return new Vector3(Mathf.Cos(u) * rr, Mathf.Sin(u) * rr, r * Mathf.Sin(w));
        }
        for (int i = 0; i < seg; i++)
            for (int j = 0; j < sides; j++)
                b.Quad(P(i, j), P(i, j + 1), P(i + 1, j + 1), P(i + 1, j));
        var m = b.Orient(p => new Vector3(p.x, p.y, 0f).normalized * R).Build();
        // smooth analytic normals
        var v = m.vertices;
        var nrm = new Vector3[v.Length];
        for (int k = 0; k < v.Length; k++)
            nrm[k] = (v[k] - new Vector3(v[k].x, v[k].y, 0f).normalized * R).normalized;
        m.normals = nrm;
        return m;
    }

    static Mesh Crystal()
    {
        var b = new MeshBuilder();
        Vector3 top = new Vector3(0f, 1.2f, 0f), bottom = new Vector3(0f, -1.2f, 0f);
        var ring = new Vector3[6];
        for (int i = 0; i < 6; i++)
        {
            float a = i * Mathf.PI / 3f;
            ring[i] = new Vector3(Mathf.Cos(a) * 0.55f, i % 2 == 0 ? 0.12f : -0.12f, Mathf.Sin(a) * 0.55f);
        }
        for (int i = 0; i < 6; i++)
        {
            int j = (i + 1) % 6;
            b.Triangle(top, ring[j], ring[i]);
            b.Triangle(bottom, ring[i], ring[j]);
        }
        return b.Orient(_ => Vector3.zero).Build();
    }

    static GameObject PickupPrefab(string name, Color color, float scale)
    {
        var root = new GameObject(name);
        if (name == "PickupCrystal")
        {
            // nitro: just a glowing crystal icon (with a soft glow behind it), always turned to the player
            var glowQ = Part("Glow", root.transform, BuiltIn(PrimitiveType.Quad),
                             Glow(name + "_Glow", new Color(0.35f, 0.9f, 1.6f), FxTex("Assets/Art/FX/EngineHalo.png")),
                             Vector3.zero, Vector3.zero, Vector3.one * 4.2f * scale);
            glowQ.AddComponent<FaceCamera>().offset = 0f;
            var icon = Part("Crystal Icon", root.transform, BuiltIn(PrimitiveType.Quad),
                            Glow(name + "_Icon", new Color(1.1f, 2.6f, 3.8f), FxTex("Assets/Art/FX/CrystalIcon.png")),
                            Vector3.zero, Vector3.zero, Vector3.one * 2.6f * scale);
            icon.AddComponent<FaceCamera>().offset = 0.05f;
            var pc = root.AddComponent<Pickup>();
            pc.radius = 1.3f * scale + 0.3f;
            return SavePrefab(root, name);
        }
        var crystal = SaveMesh(Crystal(), "Crystal");
        var mat = Lit(name + "_Crystal", color * 0.6f, 0.9f, 0.2f, null, color * 2.5f);
        var halo = Glow(name + "_Halo", color * 1.6f, null, 2.5f);
        Part("Crystal", root.transform, crystal, mat, Vector3.zero, Vector3.zero, Vector3.one * scale);
        Part("Halo", root.transform, BuiltIn(PrimitiveType.Sphere), halo, Vector3.zero, Vector3.zero, Vector3.one * 2.6f * scale);
        if (scale >= 1f)
        {
            // shield pickup: extra ring
            Part("Ring", root.transform, SaveMesh(Torus(1.5f, 0.06f, 32, 6), "PickupRing"), Glow(name + "_Ring", color * 3f),
                 Vector3.zero, new Vector3(90f, 0f, 0f), Vector3.one);
        }
        var p = root.AddComponent<Pickup>();
        p.radius = 1.3f * scale + 0.3f;
        return SavePrefab(root, name);
    }

    static GameObject FinishGate()
    {
        var neon = Glow("Gate_Neon", new Color(4.5f, 2.4f, 0.8f));
        var metal = Lit("Gate_Metal", new Color(0.25f, 0.27f, 0.3f), 0.6f, 0.8f);
        var root = new GameObject("FinishGate");
        Part("Neon", root.transform, SaveMesh(Torus(10f, 0.28f, 64, 8), "Gate_Neon"), neon, Vector3.zero, Vector3.zero, Vector3.one);
        Part("Neon Inner", root.transform, SaveMesh(Torus(9.2f, 0.12f, 64, 6), "Gate_Neon2"), neon, new Vector3(0, 0, -0.8f), Vector3.zero, Vector3.one);
        var frame = Part("Frame", root.transform, SaveMesh(Torus(10.8f, 0.7f, 48, 8), "Gate_Frame"), metal, Vector3.zero, Vector3.zero, Vector3.one);
        frame.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        var cube = BuiltIn(PrimitiveType.Cube);
        for (int i = 0; i < 8; i++)
        {
            float a = i * 45f;
            var m = Part("Module", root.transform, cube, metal, Quaternion.Euler(0, 0, a) * new Vector3(11.5f, 0, 0), new Vector3(0, 0, a),
                         new Vector3(1.6f, 1.2f, 2.2f));
            Part("Light", m.transform, cube, neon, new Vector3(0.52f, 0f, 0f), Vector3.zero, new Vector3(0.05f, 0.4f, 0.8f));
        }
        return SavePrefab(root, "FinishGate");   // static - it doesn't move or spin
    }

    // ------------------------------------------------------------------ background planets (Assets/Art/Space/Planets, made by Tools/generate_planets.py)

    public static readonly string[] PlanetNames = { "Forest", "GasGiant", "Desert", "Ice", "Lava", "City" };

    static Mesh planetSphere;

    static GameObject[] Planets()
    {
        planetSphere = null;
        var list = new GameObject[PlanetNames.Length];
        for (int i = 0; i < PlanetNames.Length; i++) list[i] = BuildPlanet(PlanetNames[i]);
        return list;
    }

    static Texture2D PlanetTex(string file, bool normal = false, bool alpha = false, bool clampU = false)
    {
        string path = $"Assets/Art/Space/Planets/{file}.png";
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        if (ti == null) return null;
        ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        ti.alphaIsTransparency = alpha;
        ti.wrapModeU = clampU ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
        ti.wrapModeV = TextureWrapMode.Clamp;
        ti.maxTextureSize = clampU ? 1024 : 4096;   // the maps are 4096 x 2048 - the planet fills a good part of the view
        ti.mipmapEnabled = true;
        ti.anisoLevel = 8;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
        ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // surface lit only by the level's star (Lab6/Planet - see the shader for why not URP Lit)
    static Material PlanetSurface(string name, Texture2D albedo, Texture2D normal, Texture2D emission, Color emissionHdr, Color rim)
    {
        var m = LoadOrCreate("Planet_" + name, Shader.Find("Lab6/Planet"));
        m.SetTexture("_BaseMap", albedo);
        m.SetColor("_BaseColor", Color.white);
        m.SetTexture("_BumpMap", normal);
        m.SetFloat("_BumpScale", 1f);
        m.SetTexture("_EmissionMap", emission);
        m.SetColor("_EmissionColor", emission != null ? emissionHdr : Color.black);
        m.SetFloat("_NightOnly", name == "Lava" ? 0.55f : 1f);   // lava glows on the day side too, city lights only at night
        m.SetFloat("_Smoothness", name == "Forest" || name == "Ice" ? 0.25f : 0.06f);
        m.SetColor("_RimColor", rim * 0.35f);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material PlanetClouds(string name, Texture2D tex)
    {
        var m = LoadOrCreate(name, Shader.Find("Lab6/PlanetClouds"));
        m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", Color.white);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material PlanetAir(string name, Color hdr)
    {
        var m = LoadOrCreate(name, Shader.Find("Lab6/PlanetAtmosphere"));
        m.SetColor("_Color", hdr);
        EditorUtility.SetDirty(m);
        return m;
    }

    // smooth UV sphere (radius 0.5 like Unity's built-in one, which has only 768 triangles - a visibly polygonal
    // edge on a planet this size). Equirectangular UVs with a seam column, tangents for the normal maps.
    static Mesh PlanetSphere(int lon = 256, int lat = 128)
    {
        var v = new List<Vector3>();
        var n = new List<Vector3>();
        var uv = new List<Vector2>();
        var t = new List<int>();
        for (int y = 0; y <= lat; y++)
        {
            float th = Mathf.PI * y / lat;                 // 0 = north pole
            for (int x = 0; x <= lon; x++)
            {
                float ph = 2f * Mathf.PI * x / lon;
                var d = new Vector3(-Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), -Mathf.Sin(th) * Mathf.Sin(ph));
                v.Add(d * 0.5f); n.Add(d); uv.Add(new Vector2((float)x / lon, 1f - (float)y / lat));
            }
        }
        int row = lon + 1;
        for (int y = 0; y < lat; y++)
            for (int x = 0; x < lon; x++)
            {
                int a = y * row + x, b = a + row;
                t.AddRange(new[] { a, a + 1, b, a + 1, b + 1, b });
            }
        var m = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        m.SetVertices(v);
        m.SetNormals(n);
        m.SetUVs(0, uv);
        m.SetTriangles(t, 0);
        m.RecalculateTangents();
        m.RecalculateBounds();
        return m;
    }

    // URP Lit switched to alpha-blended transparency (clouds, rings)
    static Material Transparent(string name, Texture2D tex, Color color, bool doubleSided)
    {
        var m = Lit(name, color, 0.1f, 0f, tex);
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.SetFloat("_Cull", doubleSided ? 0f : 2f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        m.SetOverrideTag("RenderType", "Transparent");
        EditorUtility.SetDirty(m);
        return m;
    }

    // Flat ring (annulus) in the XZ plane, UV.x = 0 at the inner and 1 at the outer radius
    static Mesh Annulus(float inner, float outer, int seg)
    {
        var v = new List<Vector3>();
        var uv = new List<Vector2>();
        var n = new List<Vector3>();
        var t = new List<int>();
        for (int i = 0; i <= seg; i++)
        {
            float a = i * Mathf.PI * 2f / seg;
            var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            v.Add(d * inner); uv.Add(new Vector2(0f, 0.5f)); n.Add(Vector3.up);
            v.Add(d * outer); uv.Add(new Vector2(1f, 0.5f)); n.Add(Vector3.up);
            if (i < seg)
            {
                int k = i * 2;
                t.AddRange(new[] { k, k + 1, k + 3, k, k + 3, k + 2 });
            }
        }
        var m = new Mesh();
        m.SetVertices(v);
        m.SetUVs(0, uv);
        m.SetNormals(n);
        m.SetTriangles(t, 0);
        m.RecalculateBounds();
        return m;
    }

    static GameObject BuildPlanet(string name)
    {
        var albedo = PlanetTex(name + "_Albedo");
        var normal = PlanetTex(name + "_Normal", true);
        var emission = PlanetTex(name + "_Emission");
        Color emissionHdr = name == "Lava" ? new Color(3f, 3f, 3f) : new Color(1.6f, 1.6f, 1.6f);
        Color atmosphere = name switch
        {
            "Forest" => new Color(0.35f, 0.7f, 1.4f),
            "GasGiant" => new Color(1.1f, 0.75f, 0.45f),
            "Desert" => new Color(1.2f, 0.75f, 0.4f),
            "Ice" => new Color(0.6f, 0.9f, 1.5f),
            "Lava" => new Color(1.6f, 0.45f, 0.15f),
            _ => new Color(0.7f, 0.75f, 0.9f),
        };

        var sphere = planetSphere != null ? planetSphere : (planetSphere = SaveMesh(PlanetSphere(), "PlanetSphere"));
        var root = new GameObject("Planet_" + name);
        var body = Part("Body", root.transform, sphere, PlanetSurface(name, albedo, normal, emission, emissionHdr, atmosphere),
                        Vector3.zero, new Vector3(0f, 0f, 12f), Vector3.one * 900f);
        body.AddComponent<Spinner>().speed = new Vector3(0f, 0.6f, 0f);
        body.GetComponent<Spinner>().bob = 0f;
        var clouds = PlanetTex(name + "_Clouds", false, true);
        if (clouds != null)
        {
            var c = Part("Clouds", root.transform, sphere, PlanetClouds("Planet_" + name + "_Clouds", clouds),
                         Vector3.zero, new Vector3(0f, 40f, 12f), Vector3.one * 912f);
            var sp = c.AddComponent<Spinner>();
            sp.speed = new Vector3(0f, 1.1f, 0f);
            sp.bob = 0f;
        }
        Part("Atmosphere", root.transform, sphere, PlanetAir("Planet_" + name + "_Atmosphere", atmosphere),
             Vector3.zero, Vector3.zero, Vector3.one * 916f);   // thin air: just above the clouds (912)
        if (name == "GasGiant")
        {
            var ringTex = PlanetTex("GasRing", false, true, true);
            Part("Ring", root.transform, SaveMesh(Annulus(560f, 1050f, 160), "PlanetRing"),
                 Transparent("Planet_GasRing", ringTex, Color.white, true), Vector3.zero, new Vector3(14f, 0f, 22f), Vector3.one);
        }
        return SavePrefab(root, "Planet_" + name);
    }
}
