using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Loading screen shown before a level starts: compiles / uploads every shader, mesh and texture the level will
// use, so there are no hitches the first time an asteroid shatters, a TIE shows up or an explosion goes off.
// Everything is rendered once (hidden behind the loading screen) a few metres in front of the camera.
public class ShaderWarmup : MonoBehaviour
{
    Image bar;
    Text status;
    CanvasGroup group;
    readonly List<GameObject> temp = new List<GameObject>();

    public static IEnumerator Run(Camera cam, FieldSpawner field, PlayerShip player, Font font)
    {
        var w = new GameObject("Loading Screen").AddComponent<ShaderWarmup>();
        w.BuildUi(font);
        yield return w.Warm(cam, field, player);
        yield return w.FadeOut();
        Destroy(w.gameObject);
    }

    // Short loading screen after a graphics setting changes (quality level / screen mode): the render pipeline
    // asset, anti-aliasing and shadow maps are switched and the shaders recompiled behind it, so the hitch
    // happens here and not later in a level. Shaders a level needs are still warmed up when the level loads.
    public static void ApplyingSettings(Font font)
    {
        var w = new GameObject("Applying Settings").AddComponent<ShaderWarmup>();
        DontDestroyOnLoad(w.gameObject);
        w.BuildUi(font);
        w.StartCoroutine(w.Applying());
    }

    IEnumerator Applying()
    {
        Progress(0.1f, "Applying graphics settings...");
        // a few rendered frames with the new settings: pipeline switch, render targets, shader variants
        for (int f = 0; f < 4; f++) { yield return null; Progress(0.1f + f * 0.2f, "Compiling shaders..."); }
        Progress(1f, "Ready");
        yield return new WaitForSecondsRealtime(0.35f);
        yield return FadeOut();
        Destroy(gameObject);
    }

    void BuildUi(Font font)
    {
        var c = gameObject.AddComponent<Canvas>();
        c.renderMode = RenderMode.ScreenSpaceOverlay;
        c.sortingOrder = 1000;
        var sc = gameObject.AddComponent<CanvasScaler>();
        sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920, 1080);
        sc.matchWidthOrHeight = 0.5f;
        group = gameObject.AddComponent<CanvasGroup>();

        var bg = Rect<Image>("Background", transform);
        bg.color = new Color(0.02f, 0.04f, 0.05f, 1f);
        var rt = bg.rectTransform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;

        var title = Rect<Text>("Title", transform);
        title.font = font;
        title.fontSize = 54;
        title.text = "LOADING";
        title.alignment = TextAnchor.MiddleCenter;
        title.color = new Color(0.85f, 0.95f, 1f);
        Place(title.rectTransform, new Vector2(0f, 60f), new Vector2(1200f, 80f));

        status = Rect<Text>("Status", transform);
        status.font = font;
        status.fontSize = 26;
        status.alignment = TextAnchor.MiddleCenter;
        status.color = new Color(0.55f, 0.75f, 0.8f);
        Place(status.rectTransform, new Vector2(0f, -10f), new Vector2(1200f, 40f));

        var track = Rect<Image>("Track", transform);
        track.color = new Color(1f, 1f, 1f, 0.12f);
        Place(track.rectTransform, new Vector2(0f, -60f), new Vector2(520f, 4f));
        bar = Rect<Image>("Bar", track.transform);
        bar.color = new Color(0.45f, 0.85f, 1f);
        var br = bar.rectTransform;
        br.anchorMin = Vector2.zero; br.anchorMax = new Vector2(0f, 1f); br.offsetMin = br.offsetMax = Vector2.zero;
    }

    static T Rect<T>(string name, Transform parent) where T : Graphic
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var g = go.AddComponent<T>();
        g.raycastTarget = false;
        return g;
    }

    static void Place(RectTransform rt, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    void Progress(float k, string text)
    {
        bar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(k), 1f);
        status.text = text;
    }

    IEnumerator Warm(Camera cam, FieldSpawner field, PlayerShip player)
    {
        Progress(0.05f, "Compiling shaders...");
        yield return null;   // show the screen first
        // (Shader.WarmupAllShaders compiles every variant of every shader - minutes of freeze - so only what the
        //  level actually draws is prepared: the GPU compiles each variant the first time it is rendered below)
        Progress(0.2f, "Compiling shaders...");
        yield return null;

        // every mesh + material combination of the level's prefabs, drawn once in view
        var prefabs = new List<GameObject>();
        if (field != null)
        {
            if (field.asteroidPrefabs != null) prefabs.AddRange(field.asteroidPrefabs);
            prefabs.Add(field.enemyPrefab);
            prefabs.Add(field.shieldPrefab);
            prefabs.Add(field.crystalPrefab);
        }
        if (player != null) { prefabs.Add(player.laserPrefab); prefabs.Add(player.torpedoPrefab); }

        Transform ct = cam.transform;
        Vector3 origin = ct.position + ct.forward * 18f;
        int i = 0;
        foreach (var p in prefabs)
        {
            if (p == null) continue;
            var copy = VisualCopy(p);
            copy.transform.position = origin + ct.right * ((i % 6) - 2.5f) * 3f + ct.up * ((i / 6) - 1f) * 3f;
            temp.Add(copy);
            i++;
        }
        Progress(0.45f, "Preparing asteroids, ships and pickups...");
        for (int f = 0; f < 3; f++) yield return null;

        // particle effects (explosions, sparks, pickup flashes) - their materials and textures too
        Progress(0.7f, "Preparing effects...");
        if (Effects.I != null)
        {
            Effects.Explosion(origin, 1f, true, Vector3.zero);
            Effects.HitSparks(origin, Color.white);
            Effects.PickupFlash(origin, Color.white);
        }
        for (int f = 0; f < 4; f++) yield return null;

        foreach (var go in temp) if (go) Destroy(go);
        temp.Clear();
        Progress(1f, "Ready");
        yield return new WaitForSecondsRealtime(0.25f);
    }

    // plain renderers only (no gameplay scripts), same meshes and materials
    static GameObject VisualCopy(GameObject prefab)
    {
        var root = new GameObject("Warmup " + prefab.name);
        foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mr = mf.GetComponent<MeshRenderer>();
            if (mr == null || mf.sharedMesh == null) continue;
            var go = new GameObject(mf.name);
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = prefab.transform.InverseTransformPoint(mf.transform.position);
            go.transform.localRotation = mf.transform.rotation;
            go.transform.localScale = mf.transform.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = mr.sharedMaterials;
        }
        foreach (var smr in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr.sharedMesh == null) continue;
            var go = new GameObject(smr.name);
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = smr.sharedMesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = smr.sharedMaterials;
        }
        // keep huge models from filling the screen: fit into ~2.5 m
        var rs = root.GetComponentsInChildren<Renderer>();
        if (rs.Length > 0)
        {
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            float s = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            if (s > 0.01f) root.transform.localScale = Vector3.one * (2.5f / s);
        }
        return root;
    }

    IEnumerator FadeOut()
    {
        for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / 0.35f)
        {
            group.alpha = 1f - t;
            yield return null;
        }
        group.alpha = 0f;
    }
}
