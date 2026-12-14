using UnityEditor;

// Import settings for the hologram pilot (Assets/Resources/Pilot): the tutorial reads the mesh's blend shapes
// at runtime to find which way the face looks, so the mesh must stay readable. No materials (the hologram has its own).
class PilotImport : AssetPostprocessor
{
    void OnPreprocessModel()
    {
        if (!assetPath.Replace('\\', '/').Contains("Resources/Pilot/")) return;
        var mi = (ModelImporter)assetImporter;
        mi.isReadable = true;
        mi.importBlendShapes = true;
        mi.importBlendShapeNormals = ModelImporterNormals.Calculate;
        mi.materialImportMode = ModelImporterMaterialImportMode.None;
        mi.importAnimation = false;
        mi.importCameras = false;
        mi.importLights = false;
    }

    void OnPreprocessTexture()
    {
        if (!assetPath.Replace('\\', '/').Contains("Resources/Pilot/")) return;
        var ti = (TextureImporter)assetImporter;
        ti.maxTextureSize = 2048;
        ti.alphaSource = TextureImporterAlphaSource.None;
    }
}
