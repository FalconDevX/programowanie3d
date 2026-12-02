using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Records gameplay frames (with HUD) for a trailer / screenshots: plays a few levels with an invulnerable ship
// and saves 1280x720 JPG frames at a fixed 30 fps into "Recording/levelN/" in the project folder
// (turn into a video with ffmpeg). Menu: Lab6 > Record Gameplay, or a "lab6_record.flag" file in the project folder.
[InitializeOnLoad]
static class GameRecorder
{
    const string Flag = "lab6_record.flag";
    const string OutDir = "Recording";
    static readonly int[] LevelsToRecord = { 0, 2, 3, 4 };
    const float Seconds = 9f, Warmup = 0.5f;
    const string KActive = "lab6rec.active", KIndex = "lab6rec.index", KFrame = "lab6rec.frame", KStart = "lab6rec.start";
    static double next;

    static GameRecorder()
    {
        EditorApplication.update += Poll;
        EditorApplication.update += Tick;
    }

    static void Poll()
    {
        if (EditorApplication.timeSinceStartup < next) return;
        next = EditorApplication.timeSinceStartup + 0.5;
        if (!File.Exists(Flag) || Application.isBatchMode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        if (EditorApplication.isPlaying) { SessionState.SetBool(KActive, false); EditorApplication.isPlaying = false; return; }
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        File.Delete(Flag);
        Begin();
    }

    [MenuItem("Lab6/Record Gameplay")]
    static void Begin()
    {
        if (EditorApplication.isPlaying) return;
        if (Directory.Exists(OutDir)) Directory.Delete(OutDir, true);
        Directory.CreateDirectory(OutDir);
        EditorSceneManager.OpenScene("Assets/Scenes/Game.unity", OpenSceneMode.Single);
        SessionState.SetBool(KActive, true);
        SessionState.SetInt(KIndex, 0);
        SessionState.SetInt(KFrame, 0);
        SessionState.SetFloat(KStart, -1f);
        GameState.level = LevelsToRecord[0];
        EditorApplication.isPlaying = true;
    }

    static void Tick()
    {
        if (!SessionState.GetBool(KActive, false) || !EditorApplication.isPlaying) return;
        int idx = SessionState.GetInt(KIndex, 0);
        int level = LevelsToRecord[idx];
        var gm = Object.FindAnyObjectByType<GameManager>();
        if (gm == null || GameState.level != level)
        {
            if (SceneManager.GetActiveScene().buildIndex != 1 || GameState.level != level)
            {
                GameState.level = level;
                SceneManager.LoadScene(1);
                SessionState.SetFloat(KStart, -1f);
            }
            return;
        }
        Time.captureFramerate = 30;
        KeepAlive(gm.player);

        // start counting once the countdown / loading is over and the ship is flying
        if (gm.player == null || gm.player.speed < 1f) return;
        float start = SessionState.GetFloat(KStart, -1f);
        if (start < 0f) { SessionState.SetFloat(KStart, Time.time); SessionState.SetInt(KFrame, 0); return; }
        float t = Time.time - start;
        if (t < Warmup) return;

        int frame = SessionState.GetInt(KFrame, 0);
        string dir = Path.Combine(OutDir, $"level{level + 1}");
        Directory.CreateDirectory(dir);
        Capture(gm.chaseCamera.GetComponent<Camera>(), Path.Combine(dir, $"f{frame:0000}.jpg"));
        SessionState.SetInt(KFrame, frame + 1);

        if (t >= Warmup + Seconds)
        {
            idx++;
            if (idx >= LevelsToRecord.Length)
            {
                SessionState.SetBool(KActive, false);
                Time.captureFramerate = 0;
                EditorApplication.isPlaying = false;
                Debug.Log("[Recorder] done - frames in " + Path.GetFullPath(OutDir));
                return;
            }
            SessionState.SetInt(KIndex, idx);
            GameState.level = LevelsToRecord[idx];
            SceneManager.LoadScene(1);
            SessionState.SetFloat(KStart, -1f);
        }
    }

    // the ship flies itself straight ahead - keep its shields full so the clip is not cut short (and no hit blinking)
    static void KeepAlive(PlayerShip ship)
    {
        if (ship == null) return;
        const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var sh = typeof(PlayerShip).GetField("shields", F);
        if (sh != null && sh.FieldType == typeof(int)) sh.SetValue(ship, 3);
        var u = typeof(PlayerShip).GetField("invulnerableUntil", F);
        u?.SetValue(ship, 0f);
    }

    static void Capture(Camera cam, string path)
    {
        const int W = 1280, H = 720;
        var rt = RenderTexture.GetTemporary(W, H, 24, RenderTextureFormat.ARGB32);
        var prev = cam.targetTexture;
        cam.targetTexture = rt;
        cam.Render();
        var act = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
        tex.Apply();
        RenderTexture.active = act;
        cam.targetTexture = prev;
        RenderTexture.ReleaseTemporary(rt);
        File.WriteAllBytes(path, tex.EncodeToJPG(90));
        Object.DestroyImmediate(tex);
    }
}
