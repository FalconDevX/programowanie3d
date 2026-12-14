using System.IO;
using UnityEditor;

// If a "lab6_buildexe.flag" file exists in the project folder, the open editor builds the Windows game
// (Build/Windows/WingsOfRepublic.exe) by itself; the flag is deleted right away.
[InitializeOnLoad]
static class AutoBuildExe
{
    const string Flag = "lab6_buildexe.flag";
    static double next;

    static AutoBuildExe() => EditorApplication.update += Poll;

    static void Poll()
    {
        if (EditorApplication.timeSinceStartup < next) return;
        next = EditorApplication.timeSinceStartup + 1.0;
        if (!File.Exists(Flag) || UnityEngine.Application.isBatchMode) return;
        if (EditorApplication.isPlaying) { EditorApplication.isPlaying = false; return; }
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        File.Delete(Flag);
        EditorApplication.delayCall += () => ProjectBuilder.BuildWindows();
    }
}
