using UnityEngine;

// A chunk of a broken asteroid: drifts slowly in a straight line, turns lazily around a random axis
// and smoothly fades (shrinks) away over the second half of its life.
public class Fragment : MonoBehaviour
{
    Vector3 velocity;
    Vector3 axis;
    float spin, life, age;
    Vector3 scale;

    public System.Action<Fragment> done;   // pooled: hand back instead of being destroyed

    public void Init(Vector3 v, float angularSpeed, float lifetime)
    {
        age = 0f;
        velocity = v;
        axis = Random.onUnitSphere;
        spin = angularSpeed;
        life = lifetime;
        scale = transform.localScale;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        age += dt;
        transform.position += velocity * dt;
        transform.Rotate(axis, spin * dt, Space.World);
        float fade = Mathf.Clamp01((life - age) / (life * 0.55f));
        transform.localScale = scale * Mathf.SmoothStep(0f, 1f, fade);
        if (age >= life)
        {
            if (done != null) { transform.localScale = scale; done(this); }
            else Destroy(gameObject);
        }
    }
}
