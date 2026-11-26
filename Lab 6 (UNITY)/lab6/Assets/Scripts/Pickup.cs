using UnityEngine;

// Collectible: shield (+1 shield) or crystal (+points).
public class Pickup : MonoBehaviour
{
    public bool shield;
    public float radius = 1.6f;
    float phase;

    void Start() => phase = Random.value * 6f;

    void Update()
    {
        transform.Rotate(0f, 90f * Time.deltaTime, 0f, Space.World);
        transform.localScale = Vector3.one * (1f + 0.12f * Mathf.Sin(Time.time * 4f + phase));
    }
}
