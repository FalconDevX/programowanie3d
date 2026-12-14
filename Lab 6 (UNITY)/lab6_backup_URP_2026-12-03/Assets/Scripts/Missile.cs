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
    const float MaxSpeed = 190f, Accel = 150f, Life = 6f, ArmTime = 0.15f;
    // gentle, physical arcs: the turn rate is limited (lower when fast - a max sideways g), it builds up and
    // eases off smoothly instead of snapping, and the seeker loses a target that slips out of its cone
    const float TurnSlow = 55f, TurnFast = 28f;   // deg/s at launch speed / at top speed
    const float TurnAccel = 70f;                  // deg/s^2 - how fast the turn itself can change
    const float SeekerCone = 60f;                 // half-angle; outside it the lock is lost
    float turnRate;                               // current turn rate (deg/s)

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
        float wantRate = 0f;
        Vector3 want = dir;
        if (target != null && age > 0.25f)
        {
            Vector3 to = target.transform.position - transform.position;
            float t = Mathf.Clamp(to.magnitude / speed, 0f, 1.5f);
            Vector3 aim = target.transform.position + target.velocity * t;
            want = (aim - transform.position).normalized;
            float off = Vector3.Angle(dir, want);
            if (off > SeekerCone) target = null;   // slipped out of the seeker's view - flies on straight
            else
            {
                float maxRate = Mathf.Lerp(TurnSlow, TurnFast, Mathf.InverseLerp(60f, MaxSpeed, speed));
                // proportional: big error -> full rate, small error -> gentle correction (no zig-zag at the end)
                wantRate = Mathf.Min(maxRate, off * 2.2f);
            }
        }
        turnRate = Mathf.MoveTowards(turnRate, wantRate, TurnAccel * dt);
        if (turnRate > 0f) dir = Vector3.RotateTowards(dir, want, turnRate * Mathf.Deg2Rad * dt, 0f);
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
