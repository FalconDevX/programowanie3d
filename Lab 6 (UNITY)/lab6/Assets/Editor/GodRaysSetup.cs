using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

// Adds the screen-space light shafts (Shaders/GodRays.shader) as a Full Screen Pass renderer feature to the
// PC renderer (used by the HIGH / ULTRA quality levels). Runs once after a script reload if it is missing.
[InitializeOnLoad]
static class GodRaysSetup
{
    const string RendererPath = "Assets/Settings/PC_Renderer.asset";
    const string MatPath = "Assets/Materials/GodRays.mat";

    static int tries;
    static GodRaysSetup() => EditorApplication.update += Poll;

    // retried for a while after a reload (the shader / renderer asset may still be importing)
    static void Poll()
    {
        if (++tries > 600 || Ensure()) EditorApplication.update -= Poll;
    }

    [MenuItem("Lab6/Setup Light Shafts")]
    static void Menu() => Ensure();

    static bool Ensure()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) return false;
        var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
        var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/GodRays.shader");
        if (data == null || shader == null)
        {
            if (tries == 600) Debug.LogWarning($"[Lab6] light shafts: renderer {(data != null)} shader {(shader != null)}");
            return false;
        }
        foreach (var f in data.rendererFeatures)
            if (f is FullScreenPassRendererFeature && f.name == "GodRays") return true;

        var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (mat == null)
        {
            mat = new Material(shader) { name = "GodRays" };
            AssetDatabase.CreateAsset(mat, MatPath);
        }
        var feature = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>();
        feature.name = "GodRays";
        feature.passMaterial = mat;
        feature.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.BeforeRenderingPostProcessing;
        feature.fetchColorBuffer = true;
        feature.requirements = ScriptableRenderPassInput.Depth;
        AssetDatabase.AddObjectToAsset(feature, data);
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out string _, out long localId);

        var so = new SerializedObject(data);
        var list = so.FindProperty("m_RendererFeatures");
        var map = so.FindProperty("m_RendererFeatureMap");
        list.arraySize++;
        list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = feature;
        map.arraySize++;
        map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssets();
        Debug.LogWarning("[Lab6] Light shafts renderer feature added.");
        return true;
    }
}
