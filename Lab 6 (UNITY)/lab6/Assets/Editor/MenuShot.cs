using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Takes clean in-game screenshots (no HUD) for the main-menu background.
// Menu: Lab6 > Capture Menu Screenshots - plays every level and saves a few 1920x1080 shots per level into
// "MenuShots/" in the project folder. Pick one and copy it over Assets/Art/UI/MenuBackground.jpg.
// Also starts by itself when a "lab6_menushot.flag" file exists in the project folder.
[InitializeOnLoad]
static class MenuShot
{
    const string Flag = "lab6_menushot.flag";
    const string OutDir = "MenuShots";
    const string KeyActive = "lab6shot.active", KeyLevel = "lab6shot.level", KeyStart = "lab6shot.start", KeyShot = "lab6shot.shot";
    static readonly float[] Times = { 1.2f, 2.2f, 3.2f };   // early, before the unpiloted ship can crash

    static MenuShot()
    {
        EditorApplication.update += CheckFlag;
        EditorApplication.update += Tick;
    }

    static double next;
    static void CheckFlag()
    {
        if (EditorApplication.timeSinceStartup < next) return;
        next = EditorApplication.timeSinceStartup + 0.5;
        if (!File.Exists(Flag) || Application.isBatchMode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        if (EditorApplication.isPlaying)
        {
            // a previous run (or the user's game) is still playing - stop it, start fresh on the next poll
            SessionState.SetBool(KeyActive, false);
            EditorApplication.isPlaying = false;
            return;
        }
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        File.Delete(Flag);
        Begin();
    }

    [MenuItem("Lab6/Capture Menu Screenshots")]
    static void Begin()
    {
        if (EditorApplication.isPlaying) return;
        Directory.CreateDirectory(OutDir);
        EditorSceneManager.OpenScene("Assets/Scenes/Game.unity", OpenSceneMode.Single);
        SessionState.SetBool(KeyActive, true);
        SessionState.SetInt(KeyLevel, 0);
        SessionState.SetInt(KeyShot, 0);
        SessionState.SetFloat(KeyStart, -1f);
        EditorApplication.isPlaying = true;
    }

    static void Tick()
    {
        if (!SessionState.GetBool(KeyActive, false)) return;
        if (!EditorApplication.isPlaying) return;
        var gm = Object.FindAnyObjectByType<GameManager>();
        if (gm == null)
        {
            // ended up outside the game scene (e.g. the ship crashed -> game over) - reload the level
            if (SceneManager.GetActiveScene().buildIndex != 1)
            {
                GameState.level = SessionState.GetInt(KeyLevel, 0);
                SceneManager.LoadScene(1);
                SessionState.SetFloat(KeyStart, -1f);
            }
            return;
        }

        int level = SessionState.GetInt(KeyLevel, 0);
        float start = SessionState.GetFloat(KeyStart, -1f);
        if (start < 0f || GameState.level != level)
        {
            if (GameState.level != level)
            {
                GameState.level = level;
                SceneManager.LoadScene(1);
                SessionState.SetFloat(KeyStart, -1f);
                return;
            }
            SessionState.SetFloat(KeyStart, Time.time);
            return;
        }

        int shot = SessionState.GetInt(KeyShot, 0);
        if (Time.time - start < Times[shot]) return;

        if (gm.player != null && !gm.player.IsDestroyed)
            Capture(gm.chaseCamera, gm.player, Path.Combine(OutDir, $"level{level + 1}_{shot + 1}.jpg"));

        shot++;
        if (shot >= Times.Length || gm.player == null || gm.player.IsDestroyed)
        {
            shot = 0;
            level++;
            if (level >= Levels.All.Length)
            {
                SessionState.SetBool(KeyActive, false);
                EditorApplication.isPlaying = false;
                Debug.Log("[MenuShot] done - screenshots in " + Path.GetFullPath(OutDir));
                return;
            }
            SessionState.SetInt(KeyLevel, level);
        }
        SessionState.SetInt(KeyShot, shot);
    }

    static void Capture(ChaseCamera chase, PlayerShip ship, string path)
    {
        var cam = chase.GetComponent<Camera>();
        // the camera sits at the pilot's eye - hide the whole ship so only space and asteroids are in frame
        var hidden = new System.Collections.Generic.List<Renderer>();
        foreach (var r in ship.GetComponentsInChildren<Renderer>()) if (r.enabled) { r.enabled = false; hidden.Add(r); }
        var canvases = Object.FindObjectsByType<Canvas>();
        foreach (var c in canvases) c.enabled = false;

        const int W = 1920, H = 1080;
        var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
        rt.antiAliasing = 4;
        var prevTarget = cam.targetTexture;
        cam.targetTexture = rt;
        cam.aspect = (float)W / H;
        cam.Render();
        var prevActive = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
        tex.Apply();
        RenderTexture.active = prevActive;
        cam.targetTexture = prevTarget;
        cam.ResetAspect();
        rt.Release();
        Object.DestroyImmediate(rt);

        File.WriteAllBytes(path, tex.EncodeToJPG(92));
        Object.DestroyImmediate(tex);
        foreach (var c in canvases) if (c) c.enabled = true;
        foreach (var r in hidden) if (r) r.enabled = true;
        Debug.Log("[MenuShot] saved " + path);
    }
}
