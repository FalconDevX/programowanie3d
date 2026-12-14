using System.IO;
using UnityEditor;

// If a "lab6_rebuild.flag" file exists in the project folder, after a script reload the editor rebuilds
// the scenes by itself (the flag is deleted right away).
[InitializeOnLoad]
static class AutoRebuild
{
    const string Flag = "lab6_rebuild.flag";

    static AutoRebuild()
    {
        EditorApplication.delayCall += Check;
    }

    static void Check()
    {
        if (!File.Exists(Flag) || UnityEngine.Application.isBatchMode) return;
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += Check;
            return;
        }
        File.Delete(Flag);
        ProjectBuilder.BuildScenes();
    }
}
