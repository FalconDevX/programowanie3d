using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;

// If a "lab6_play.flag" file exists in the project folder, the editor stops Play mode (if running),
// opens the Menu scene and starts the game (the flag is deleted right away). A level number in the flag
// (e.g. "6") starts that level directly, "t" the training mission.
[InitializeOnLoad]
static class AutoPlay
{
    const string Flag = "lab6_play.flag";
    static double next;

    static AutoPlay()
    {
        EditorApplication.update += Poll;
        // errors and warnings also go to Logs/lab6_console.log (handy when the Editor.log is not available)
        UnityEngine.Application.logMessageReceivedThreaded += (msg, stack, type) =>
        {
            if (type == UnityEngine.LogType.Log) return;
            try { File.AppendAllText("Logs/lab6_console.log", $"[{System.DateTime.Now:HH:mm:ss}] {type}: {msg}\n{stack}\n"); } catch { }
        };
    }

    static void Poll()
    {
        // after entering Play mode: switch the game scene to the requested level
        int want = SessionState.GetInt("lab6play.level", 0);
        if (want > 0 && EditorApplication.isPlaying)
        {
            SessionState.SetInt("lab6play.level", 0);
            bool training = want == 99;
            if (training || GameState.level != want - 1)
            {
                GameState.tutorial = training;
                if (!training) GameState.level = want - 1;
                UnityEngine.SceneManagement.SceneManager.LoadScene(1);
            }
        }
        if (EditorApplication.timeSinceStartup < next) return;
        next = EditorApplication.timeSinceStartup + 0.5;
        if (!File.Exists(Flag) || UnityEngine.Application.isBatchMode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        if (EditorApplication.isPlaying)
        {
            EditorApplication.isPlaying = false;   // the game starts again from the menu on the next poll
            return;
        }
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        // the flag may hold a level number (1..) - then that level starts straight away, without the menu
        string arg = File.ReadAllText(Flag).Trim().ToLowerInvariant();
        int.TryParse(arg, out int level);
        if (arg == "t") level = 99;   // "t" = the training mission
        File.Delete(Flag);
        EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
        SessionState.SetInt("lab6play.level", level);   // survives the domain reload of entering Play mode
        EditorSceneManager.OpenScene(level > 0 ? "Assets/Scenes/Game.unity" : "Assets/Scenes/Menu.unity", OpenSceneMode.Single);
        EditorApplication.isPlaying = true;
    }
}
