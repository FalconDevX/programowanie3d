using UnityEngine;

// Enemy fighter. "Passers" fly a straight line; "chasers" come head-on, then turn around in a smooth arc
// (limited turn rate) and hunt the player for a while before breaking off. Firing is handled by FieldSpawner.
public class EnemyFighter : MonoBehaviour
{
    public float radius = 1.7f;
    public int health = 2;
    public Vector3 velocity;
    public bool flybyPlayed;
    [HideInInspector] public bool chaser;
    [HideInInspector] public float fireCooldown;
    public float turnRate = 55f;          // deg/s - TIEs are nimble but can't snap around
    public float huntTime = 24f;          // seconds of chasing before breaking off
    float speed, age, phase, wobble, bank;

    public void Init(Vector3 v, bool chase = false)
    {
        velocity = v;
        speed = v.magnitude;
        chaser = chase;
        fireCooldown = Random.Range(1.5f, 3f);
        phase = Random.value * 10f;
        wobble = Random.Range(0f, 1.2f);
        transform.rotation = Quaternion.LookRotation(v.normalized, Vector3.up);
    }

    public bool Hunting => chaser && age < huntTime;

    // smooth pursuit of a target point (called by FieldSpawner every frame)
    public void Steer(Vector3 target, float dt)
    {
        if (!Hunting) return;
        Vector3 dir = velocity.normalized;
        Vector3 want = (target - transform.position).normalized;
        Vector3 nd = Vector3.RotateTowards(dir, want, turnRate * Mathf.Deg2Rad * dt, 0f);
        // bank into the turn
        float side = Vector3.Dot(Vector3.Cross(dir, nd), transform.up);
        bank = Mathf.Lerp(bank, Mathf.Clamp(-side * 4000f, -60f, 60f), 1f - Mathf.Exp(-4f * dt));
        velocity = nd * speed;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        age += dt;
        transform.position += velocity * dt;
        transform.rotation = Quaternion.LookRotation(velocity.normalized, Vector3.up)
                             * Quaternion.Euler(0f, 0f, bank + Mathf.Sin(Time.time * 1.7f + phase) * 12f * wobble);
    }
}
