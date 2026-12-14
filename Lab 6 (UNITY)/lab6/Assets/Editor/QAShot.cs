using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Quick look at a level for checking visuals / performance: plays the level(s) listed in the
// LAB6_QA_LEVELS environment variable (e.g. "1,2"; default "2"), saves a few 1920x1080 shots with the ship
// visible into "QAShots/", logs the average FPS, frame time and number of active rocks, then quits the editor.
// Start: Unity.exe -projectPath <project> -executeMethod QAShot.Begin
[InitializeOnLoad]
static class QAShot
{
    const string OutDir = "QAShots";
    const string KeyActive = "qa.active", KeyIdx = "qa.idx", KeyStart = "qa.start", KeyShot = "qa.shot",
                 KeyFrames = "qa.frames", KeyFpsStart = "qa.fpsstart", KeyLevels = "qa.levels";
    static readonly float[] Times = { 2.5f, 4.5f, 6.5f };
    const float MeasureFrom = 2f, MeasureTo = 7f;

    const string Flag = "lab6_qa.flag";   // its content = the levels, e.g. "2,1"
    static double nextPoll;

    static QAShot()
    {
        EditorApplication.update += Tick;
        EditorApplication.update += PollFlag;
    }

    static void PollFlag()
    {
        if (EditorApplication.timeSinceStartup < nextPoll) return;
        nextPoll = EditorApplication.timeSinceStartup + 0.5;
        if (!File.Exists(Flag) || Application.isBatchMode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
        string levels = File.ReadAllText(Flag).Trim();
        File.Delete(Flag);
        System.Environment.SetEnvironmentVariable("LAB6_QA_LEVELS", levels);
        Begin();
    }

    [MenuItem("Lab6/QA Shot (level 2)")]
    static void FromMenu() => Begin();

    // only an editor started just for this (-executeMethod QAShot.Begin) is closed at the end
    static bool StartedForQA => System.Environment.CommandLine.Contains("QAShot.Begin");

    public static void Begin()
    {
        Directory.CreateDirectory(OutDir);
        string lv = System.Environment.GetEnvironmentVariable("LAB6_QA_LEVELS");
        SessionState.SetString(KeyLevels, string.IsNullOrEmpty(lv) ? "2" : lv);
        SessionState.SetInt(KeyIdx, 0);
        SessionState.SetInt(KeyShot, 0);
        SessionState.SetFloat(KeyStart, -1f);
        SessionState.SetBool(KeyActive, true);
        GameState.level = Level(0);
        GameState.tutorial = false;
        EditorSceneManager.OpenScene("Assets/Scenes/Game.unity", OpenSceneMode.Single);
        EditorApplication.isPlaying = true;
    }

    static int[] LevelList()
    {
        var parts = SessionState.GetString(KeyLevels, "2").Split(',');
        var r = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++) r[i] = Mathf.Clamp(int.Parse(parts[i].Trim()) - 1, 0, Levels.All.Length - 1);
        return r;
    }
    static int Level(int idx) => LevelList()[idx];

    static void Tick()
    {
        if (!SessionState.GetBool(KeyActive, false) || !EditorApplication.isPlaying) return;
        var gm = Object.FindAnyObjectByType<GameManager>();
        int idx = SessionState.GetInt(KeyIdx, 0);
        if (gm == null || GameState.level != Level(idx))
        {
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex != 1 || (gm != null && GameState.level != Level(idx)))
            {
                GameState.level = Level(idx);
                GameState.tutorial = false;
                UnityEngine.SceneManagement.SceneManager.LoadScene(1);
                SessionState.SetFloat(KeyStart, -1f);
            }
            return;
        }
        float start = SessionState.GetFloat(KeyStart, -1f);
        if (start < 0f) { SessionState.SetFloat(KeyStart, Time.realtimeSinceStartup); SessionState.SetInt(KeyFrames, -1); return; }
        float t = Time.realtimeSinceStartup - start;

        // frame counting between MeasureFrom and MeasureTo (real time)
        int frames = SessionState.GetInt(KeyFrames, -1);
        if (t >= MeasureFrom && frames < 0) { SessionState.SetInt(KeyFrames, Time.frameCount); SessionState.SetFloat(KeyFpsStart, t); }

        int shot = SessionState.GetInt(KeyShot, 0);
        if (shot < Times.Length && t >= Times[shot])
        {
            if (gm.player != null) Capture(gm.chaseCamera.GetComponent<Camera>(), Path.Combine(OutDir, $"level{Level(idx) + 1}_{shot + 1}.jpg"));
            SessionState.SetInt(KeyShot, shot + 1);
        }
        if (t < MeasureTo || shot < Times.Length) return;

        float span = t - SessionState.GetFloat(KeyFpsStart, MeasureFrom);
        int n = Time.frameCount - SessionState.GetInt(KeyFrames, Time.frameCount);
        var field = Object.FindAnyObjectByType<FieldSpawner>();
        int rocks = 0, rocksVisible = 0;
        foreach (var a in Object.FindObjectsByType<Asteroid>(FindObjectsInactive.Exclude))
        {
            rocks++;
            foreach (var r in a.GetComponentsInChildren<Renderer>()) if (r.isVisible) { rocksVisible++; break; }
        }
        Debug.Log($"[QAShot] level {Level(idx) + 1}: {n / Mathf.Max(0.01f, span):F1} FPS ({span * 1000f / Mathf.Max(1, n):F1} ms), " +
                  $"active rocks {rocks}, visible {rocksVisible}, renderers {Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude).Length}, " +
                  $"particle systems {Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Exclude).Length}");

        idx++;
        if (idx >= LevelList().Length)
        {
            SessionState.SetBool(KeyActive, false);
            EditorApplication.isPlaying = false;
            Debug.Log("[QAShot] done");
            if (StartedForQA) EditorApplication.delayCall += () => EditorApplication.Exit(0);
            return;
        }
        SessionState.SetInt(KeyIdx, idx);
        SessionState.SetInt(KeyShot, 0);
        SessionState.SetFloat(KeyStart, -1f);
        GameState.level = Level(idx);
        UnityEngine.SceneManagement.SceneManager.LoadScene(1);
    }

    static void Capture(Camera cam, string path)
    {
        const int W = 1920, H = 1080;
        var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        var prev = cam.targetTexture;
        cam.targetTexture = rt;
        cam.aspect = (float)W / H;
        cam.Render();
        var active = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
        tex.Apply();
        RenderTexture.active = active;
        cam.targetTexture = prev;
        cam.ResetAspect();
        rt.Release();
        Object.DestroyImmediate(rt);
        File.WriteAllBytes(path, tex.EncodeToJPG(90));
        Object.DestroyImmediate(tex);
        Debug.Log("[QAShot] saved " + path);
    }
}
