using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

// HDRP diagnostics: plays level 1 and, 3 s in, saves the same frame with one part of the look switched off at a time
// (QAShots/diag_*.jpg) - shows which effect is responsible when the picture looks wrong.
// Start: Unity.exe -projectPath <project> -executeMethod RenderDiag.Begin
[InitializeOnLoad]
static class RenderDiag
{
    const string KeyActive = "diag.active", KeyStart = "diag.start";

    static RenderDiag() => EditorApplication.update += Tick;

    public static void Begin()
    {
        Directory.CreateDirectory("QAShots");
        HdrpMigration.MistTexture();
        HdrpMigration.XWingMaterials();
        HdrpMigration.NebulaSky();
        HdrpMigration.CockpitMaterials();
        HdrpMigration.DestroyerMaterial();
        SessionState.SetBool(KeyActive, true);
        SessionState.SetFloat(KeyStart, -1f);
        var lv = System.Environment.GetEnvironmentVariable("LAB6_DIAG_LEVEL");
        GameState.level = string.IsNullOrEmpty(lv) ? 0 : int.Parse(lv) - 1;
        SessionState.SetInt("diag.level", GameState.level);
        GameState.tutorial = false;
        EditorSceneManager.OpenScene("Assets/Scenes/Game.unity", OpenSceneMode.Single);
        EditorApplication.isPlaying = true;
    }

    static void Tick()
    {
        if (!SessionState.GetBool(KeyActive, false) || !EditorApplication.isPlaying) return;
        var gm = Object.FindAnyObjectByType<GameManager>();
        if (gm == null) return;
        float start = SessionState.GetFloat(KeyStart, -1f);
        if (start < 0f) { SessionState.SetFloat(KeyStart, Time.realtimeSinceStartup); return; }
        if (Time.realtimeSinceStartup - start < 3f) return;
        SessionState.SetBool(KeyActive, false);

        var cam = gm.chaseCamera.GetComponent<Camera>();
        Debug.Log($"[Diag] fog {RenderSettings.fog} {RenderSettings.fogColor} {RenderSettings.fogDensity}  sun {(RenderSettings.sun ? RenderSettings.sun.intensity : -1)}  " +
                  $"fogvec {Shader.GetGlobalVector("_Lab6FogColor")} rays {Shader.GetGlobalVector("_GodRaySun")} amb {Shader.GetGlobalColor("_Lab6Ambient")} suncol {Shader.GetGlobalColor("_Lab6SunColor")}");
        var hd = cam.GetComponent<HDAdditionalCameraData>();
        Debug.Log($"[Diag] camera clear {hd?.clearColorMode} aa {hd?.antialiasing} custom {hd?.customRenderingSettings} far {cam.farClipPlane}");
        foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
        {
            if (!r.isVisible) continue;
            foreach (var m in r.sharedMaterials)
                if (m != null && (m.shader == null || !m.shader.isSupported || m.shader.name.Contains("Universal") || m.shader.name.Contains("Error")))
                    Debug.Log($"[Diag] odd shader on {r.name}: {(m.shader ? m.shader.name : "null")} ({m.name})");
        }

        var sk = RenderSettings.skybox;
        Debug.Log($"[Diag] skybox {(sk ? sk.name + " / " + sk.shader.name + " supported " + sk.shader.isSupported + " passes " + sk.passCount + " bake " + sk.FindPass("SpaceSkyBake") + " render " + sk.FindPass("SpaceSkyRender") : "null")}");
        var stack = HDCamera.GetOrCreate(cam).volumeStack;
        var env = stack.GetComponent<VisualEnvironment>();
        var ss = stack.GetComponent<SpaceSky>();
        Debug.Log($"[Diag] env skyType {env.skyType.value} ambient {env.skyAmbientMode.value}  spacesky active {ss?.active} mat {(ss?.material.value ? ss.material.value.name : "null")} intensity mode {ss?.skyIntensityMode.value} exp {ss?.exposure.value} mult {ss?.multiplier.value}");
        foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            if (r.sharedMaterial != null && r.sharedMaterial.shader.name.StartsWith("Lab6/Planet"))
            {
                var vp = cam.WorldToViewportPoint(r.bounds.center);
                Debug.Log($"[Diag] planet {r.name} {r.sharedMaterial.shader.name} supported {r.sharedMaterial.shader.isSupported} enabled {r.enabled} visible {r.isVisible} layer {r.gameObject.layer} camMask {(cam.cullingMask >> r.gameObject.layer) & 1} viewport {vp} size {r.bounds.extents.magnitude:F0} q{r.sharedMaterial.renderQueue}");
            }
        var sunDir = -RenderSettings.sun.transform.forward;
        Debug.Log($"[Diag] sun viewport {cam.WorldToViewportPoint(cam.transform.position + sunDir * 1000f)} camfwd {cam.transform.forward} sunDir {sunDir}");
        Shot(cam, "all");
        // the player's ship from outside: behind / above / side
        var ship = Object.FindAnyObjectByType<PlayerShip>();
        if (ship != null)
        {
            var go = new GameObject("Diag Cam");
            var c2 = go.AddComponent<Camera>();
            go.AddComponent<HDAdditionalCameraData>();
            c2.nearClipPlane = 0.05f; c2.farClipPlane = 5000f; c2.fieldOfView = 40f;
            ship.visual.SetActive(true);
            foreach (var r in ship.visual.GetComponentsInChildren<Renderer>())
                foreach (var m in r.sharedMaterials)
                {
                    if (m != null) Debug.Log($"[Diag] xwr {r.name} layer {r.renderingLayerMask} go {r.gameObject.layer} shadows {r.shadowCastingMode} recv {r.receiveShadows} probe {r.lightProbeUsage} kw {string.Join(",", m.shaderKeywords)} surf {(m.HasProperty("_SurfaceType") ? m.GetFloat("_SurfaceType") : -1)} q {m.renderQueue} alpha {(m.HasProperty("_AlphaCutoffEnable") ? m.GetFloat("_AlphaCutoffEnable") : -1)} met {(m.HasProperty("_Metallic") ? m.GetFloat("_Metallic") : -1)}");
                    if (m != null) Debug.Log($"[Diag] xw {r.name} {m.name} {m.shader.name} base {(m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor").ToString() : "-")} map {(m.HasProperty("_BaseColorMap") && m.GetTexture("_BaseColorMap") ? m.GetTexture("_BaseColorMap").name : "-")} path {UnityEditor.AssetDatabase.GetAssetPath(m)}");
                }
            foreach (var cp in Object.FindObjectsByType<Cockpit>(FindObjectsInactive.Exclude)) cp.gameObject.SetActive(false);
            Vector3 sp = ship.transform.position;
            var views = new[] { new Vector3(-3f, 1.6f, -4.5f), new Vector3(4f, 0.8f, 2f), new Vector3(0.5f, 5f, 0.5f) };
            for (int v = 0; v < views.Length; v++)
            {
                go.transform.position = sp + ship.transform.rotation * views[v];
                go.transform.LookAt(sp);
                Shot(c2, "ship" + v);
            }
            Object.DestroyImmediate(go);
        }
        var sd = GameObject.Find("Star Destroyer 1");
        if (sd != null)
        {
            var go2 = new GameObject("Diag SD Cam");
            var c3 = go2.AddComponent<Camera>();
            go2.AddComponent<HDAdditionalCameraData>();
            c3.nearClipPlane = 0.5f; c3.farClipPlane = 14000f; c3.fieldOfView = 35f;
            var tur = sd.transform.Find("Turbolaser Turret");
            Vector3 tp = tur != null ? tur.position : sd.transform.position;
            go2.transform.position = tp + sd.transform.up * 45f - sd.transform.forward * 60f + (tp - sd.transform.position).normalized * 40f;
            go2.transform.LookAt(tp);
            Debug.Log("[Diag] turret found: " + (tur != null));
            Shot(c3, "destroyer");
            Object.DestroyImmediate(go2);
        }
        Toggle(cam, "no_rocks", r => r.GetComponentInParent<Asteroid>() != null || (r.sharedMaterial != null && (r.sharedMaterial.name.Contains("Asteroid") || r.sharedMaterial.name.Contains("Rock"))) || r is ParticleSystemRenderer, null);
        Toggle(cam, "planet_only", r => r.sharedMaterial == null || !r.sharedMaterial.shader.name.StartsWith("Lab6/Planet"), null);
        var vols = Object.FindObjectsByType<CustomPassVolume>(FindObjectsInactive.Exclude);
        foreach (var v in vols) if (v.injectionPoint == CustomPassInjectionPoint.BeforePostProcess) v.enabled = false;
        Shot(cam, "no_rays");
        foreach (var v in vols) v.enabled = true;
        // only the sky: every renderer off, no custom passes
        Toggle(cam, "sky_only", r => true, l => false);
        var passes = Object.FindObjectsByType<CustomPassVolume>(FindObjectsInactive.Exclude);
        foreach (var p in passes) p.enabled = false;
        Shot(cam, "no_custom_passes");
        foreach (var p in passes) p.enabled = true;

        var atm = GameObject.Find("Atmosphere");
        if (atm != null)
        {
            foreach (Transform c in atm.transform)
            {
                c.gameObject.SetActive(false);
                Shot(cam, "no_" + c.name.Replace(' ', '_'));
                c.gameObject.SetActive(true);
            }
            atm.SetActive(false);
            Shot(cam, "no_atmosphere");
            atm.SetActive(true);
        }
        var dust = GameObject.Find("Space Dust");
        if (dust != null) { dust.SetActive(false); Shot(cam, "no_dust"); dust.SetActive(true); }

        foreach (var v in Object.FindObjectsByType<Volume>(FindObjectsInactive.Exclude)) Debug.Log($"[Diag] volume {v.name} global {v.isGlobal} prio {v.priority} weight {v.weight} profile {(v.sharedProfile ? v.sharedProfile.name : "-")}");

        // everything transparent off
        var off = new System.Collections.Generic.List<Renderer>();
        foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            if (r.enabled && r.sharedMaterial != null && r.sharedMaterial.renderQueue > 2500) { r.enabled = false; off.Add(r); }
        Shot(cam, "no_transparent");
        foreach (var r in off) r.enabled = true;

        Toggle(cam, "no_lights", r => false, l => true);
        Toggle(cam, "no_glow", r => r.sharedMaterial != null && r.sharedMaterial.shader.name == "Lab6/Glow", null);
        Toggle(cam, "no_lit", r => r.sharedMaterial != null && r.sharedMaterial.shader.name.StartsWith("HDRP/"), null);
        Toggle(cam, "no_particles", r => r is ParticleSystemRenderer || r is TrailRenderer, null);
        Toggle(cam, "no_other", r => r.sharedMaterial != null && !r.sharedMaterial.shader.name.StartsWith("HDRP/") && r.sharedMaterial.shader.name != "Lab6/Glow" && !(r is ParticleSystemRenderer), null);
        foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            if (r.isVisible && r.sharedMaterial != null) Debug.Log($"[Diag] visible {r.GetType().Name} {r.name} {r.sharedMaterial.shader.name} {r.sharedMaterial.name} q{r.sharedMaterial.renderQueue}");
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude)) Debug.Log($"[Diag] light {l.name} {l.type} {l.intensity} unit {l.lightUnit} range {l.range} col {l.color}");
        var hdc = cam.GetComponent<HDAdditionalCameraData>();
        hdc.customRenderingSettings = true;
        var mask = hdc.renderingPathCustomFrameSettingsOverrideMask; var fs = hdc.renderingPathCustomFrameSettings;
        mask.mask[(uint)FrameSettingsField.Postprocess] = true; fs.SetEnabled(FrameSettingsField.Postprocess, false);
        hdc.renderingPathCustomFrameSettingsOverrideMask = mask; hdc.renderingPathCustomFrameSettings = fs;
        Shot(cam, "no_post");

        EditorApplication.isPlaying = false;
        Debug.Log("[Diag] done");
        EditorApplication.delayCall += () => EditorApplication.Exit(0);
    }

    static void Toggle(Camera cam, string name, System.Func<Renderer, bool> rend, System.Func<Light, bool> light)
    {
        var rs = new System.Collections.Generic.List<Renderer>();
        var ls = new System.Collections.Generic.List<Light>();
        if (rend != null) foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude)) if (r.enabled && rend(r)) { r.enabled = false; rs.Add(r); }
        if (light != null) foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude)) if (l.enabled && light(l)) { l.enabled = false; ls.Add(l); }
        Shot(cam, name);
        foreach (var r in rs) r.enabled = true;
        foreach (var l in ls) l.enabled = true;
    }

    static void Shot(Camera cam, string name)
    {
        const int W = 960, H = 540;
        var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBHalf);
        var prev = cam.targetTexture;
        cam.targetTexture = rt;
        cam.Render();
        cam.Render();
        var active = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(W, H, TextureFormat.RGBAHalf, false);
        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
        tex.Apply();
        var px = tex.GetPixels();
        float avg = 0f, mx = 0f; foreach (var p in px) { avg += p.r + p.g + p.b; mx = Mathf.Max(mx, Mathf.Max(p.r, Mathf.Max(p.g, p.b))); } avg /= px.Length * 3f;
        var outTex = new Texture2D(W, H, TextureFormat.RGB24, false);
        for (int i = 0; i < px.Length; i++) { var c = px[i]; px[i] = new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b)); }
        outTex.SetPixels(px); outTex.Apply();
        RenderTexture.active = active;
        cam.targetTexture = prev;
        rt.Release();
        File.WriteAllBytes($"QAShots/diag{SessionState.GetInt("diag.level", 0) + 1}_{name}.jpg", outTex.EncodeToJPG(85));
        Debug.Log($"[Diag] {name}: average {avg:F3} max {mx:F2}");
    }
}
