using UnityEngine;
using UnityEngine.Rendering.Universal;

// Enables / disables post-processing and anti-aliasing according to the graphics quality setting.
[RequireComponent(typeof(Camera))]
public class CameraQuality : MonoBehaviour
{
    UniversalAdditionalCameraData data;

    void Awake()
    {
        data = GetComponent<Camera>().GetUniversalAdditionalCameraData();
        Settings.Changed += Refresh;
        Refresh();
    }

    void OnDestroy() => Settings.Changed -= Refresh;

    void Refresh()
    {
        int q = Settings.Quality;
        data.renderPostProcessing = q >= 1;
        data.antialiasing = q >= 2 ? AntialiasingMode.SubpixelMorphologicalAntiAliasing : AntialiasingMode.None;
        data.antialiasingQuality = q >= 3 ? AntialiasingQuality.High : AntialiasingQuality.Medium;
        QualitySettings.vSyncCount = 1;
    }
}
