using UnityEngine;

// Slow "Ken Burns" drift of the menu background image (subtle zoom and pan).
public class BackgroundDrift : MonoBehaviour
{
    public float zoom = 0.06f;
    public Vector2 pan = new Vector2(18f, 8f);
    public float period = 40f;

    RectTransform rt;

    void Awake() => rt = (RectTransform)transform;

    void Update()
    {
        float t = Time.unscaledTime * Mathf.PI * 2f / period;
        rt.localScale = Vector3.one * (1.04f + zoom * (0.5f + 0.5f * Mathf.Sin(t)));
        rt.anchoredPosition = new Vector2(Mathf.Sin(t * 0.7f) * pan.x, Mathf.Cos(t * 0.5f) * pan.y);
    }
}
