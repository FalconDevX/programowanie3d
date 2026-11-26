using UnityEngine;

// Simple rotation + bobbing (decorations in menus / screens, finish gate)
public class Spinner : MonoBehaviour
{
    public Vector3 speed = new Vector3(0f, 20f, 0f);
    public float bob = 0.15f;
    Vector3 start;

    void Start() => start = transform.localPosition;

    void Update()
    {
        transform.Rotate(speed * Time.unscaledDeltaTime, Space.World);
        if (bob > 0f)
            transform.localPosition = start + Vector3.up * Mathf.Sin(Time.unscaledTime * 1.3f) * bob;
    }
}
