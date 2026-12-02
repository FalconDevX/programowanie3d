using UnityEngine;

// Homing missile: accelerates after launch and follows its locked target in a smooth arc (limited turn rate,
// aiming slightly ahead of it). It blows up on whatever it touches first - the target, another fighter or an
// asteroid in the way. Without a target (or if the target dies) it just flies straight.
public class Missile : MonoBehaviour
{
    EnemyFighter target;
    FieldSpawner field;
    Vector3 velocity;
    float speed, age;
    const float MaxSpeed = 190f, Accel = 150f, TurnRate = 95f, Life = 6f, ArmTime = 0.15f;

    public void Init(FieldSpawner f, Vector3 v, EnemyFighter t)
    {
        field = f;
        velocity = v;
        speed = v.magnitude;
        target = t;
        transform.rotation = Quaternion.LookRotation(v.normalized);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        age += dt;
        speed = Mathf.Min(MaxSpeed, speed + Accel * dt);
        Vector3 dir = velocity.normalized;
        if (target != null && age > 0.2f)
        {
            Vector3 to = target.transform.position - transform.position;
            float t = Mathf.Clamp(to.magnitude / speed, 0f, 1.5f);
            Vector3 aim = target.transform.position + target.velocity * t;
            dir = Vector3.RotateTowards(dir, (aim - transform.position).normalized, TurnRate * Mathf.Deg2Rad * dt, 0f);
        }
        velocity = dir * speed;
        Vector3 a = transform.position, b = a + velocity * dt;
        if (age > ArmTime && field != null && field.MissileSweep(a, b, out Vector3 hit)) { Explode(hit); return; }
        transform.SetPositionAndRotation(b, Quaternion.LookRotation(dir));
        if (age > Life) Explode(b);
    }

    void Explode(Vector3 p)
    {
        Effects.Explosion(p, 1.1f, false, Vector3.zero);
        if (SoundManager.I) SoundManager.Play(SoundManager.I.explosion, 0.6f, 1.15f);
        // let the smoke trail finish instead of vanishing with the missile
        var trail = GetComponentInChildren<TrailRenderer>();
        if (trail) { trail.transform.SetParent(null); trail.emitting = false; Destroy(trail.gameObject, trail.time); }
        Destroy(gameObject);
    }
}
