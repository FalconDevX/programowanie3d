using UnityEngine;

// Enemy fighter: flies in a straight line at its own speed (does not chase the player).
public class EnemyFighter : MonoBehaviour
{
    public float radius = 1.7f;
    public int health = 2;
    public Vector3 velocity;
    public bool flybyPlayed;
    float phase, wobble;

    public void Init(Vector3 v)
    {
        velocity = v;
        phase = Random.value * 10f;
        wobble = Random.Range(0f, 1.2f);
        transform.rotation = Quaternion.LookRotation(v.normalized, Vector3.up);
    }

    void Update()
    {
        transform.position += velocity * Time.deltaTime;
        // slight roll in flight, the course never changes
        transform.rotation = Quaternion.LookRotation(velocity.normalized, Vector3.up)
                             * Quaternion.Euler(0f, 0f, Mathf.Sin(Time.time * 1.7f + phase) * 12f * wobble);
    }
}
