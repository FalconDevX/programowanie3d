using UnityEngine;

// Enables / disables post-processing and anti-aliasing according to the graphics quality setting (HDRP camera
// settings, see Lab6Render.ApplyCameraQuality).
[RequireComponent(typeof(Camera))]
public class CameraQuality : MonoBehaviour
{
    Camera cam;

    void Awake()
    {
        cam = GetComponent<Camera>();
        Settings.Changed += Refresh;
        Refresh();
    }

    void OnDestroy() => Settings.Changed -= Refresh;

    void Refresh()
    {
        Lab6Render.ApplyCameraQuality(cam, Settings.Quality);
        QualitySettings.vSyncCount = 1;
    }
}
