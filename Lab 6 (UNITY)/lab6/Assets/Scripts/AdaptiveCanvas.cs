using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Keeps every "scale with screen size" canvas readable in any window shape: the layouts are designed for 16:9,
// so on narrower windows (16:10 / 3:2 / 4:3 laptops, small windows) the UI is scaled to fit the WIDTH
// (nothing gets cut off at the sides or overlaps), and on wider ones to fit the HEIGHT.
public class AdaptiveCanvas : MonoBehaviour
{
    const float DesignAspect = 16f / 9f;
    CanvasScaler scaler;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        SceneManager.sceneLoaded += (s, m) => AttachAll();
    }

    static void AttachAll()
    {
        foreach (var sc in Object.FindObjectsByType<CanvasScaler>(FindObjectsInactive.Include))
            if (sc.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize && sc.GetComponent<AdaptiveCanvas>() == null)
                sc.gameObject.AddComponent<AdaptiveCanvas>();
    }

    void Awake()
    {
        scaler = GetComponent<CanvasScaler>();
        Apply();
    }

    void Update() => Apply();

    void Apply()
    {
        if (scaler == null || Screen.height <= 0) return;
        float aspect = Screen.width / (float)Screen.height;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = aspect < DesignAspect ? 0f : 1f;
    }
}
