using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;

// If a "lab6_play.flag" file exists in the project folder, the editor stops Play mode (if running),
// opens the Menu scene and starts the game (the flag is deleted right away).
[InitializeOnLoad]
static class AutoPlay
{
    const string Flag = "lab6_play.flag";
    static double next;

    static AutoPlay()
    {
        EditorApplication.update += Poll;
    }

    static void Poll()
    {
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
        File.Delete(Flag);
        EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
        EditorSceneManager.OpenScene("Assets/Scenes/Menu.unity", OpenSceneMode.Single);
        EditorApplication.isPlaying = true;
    }
}
