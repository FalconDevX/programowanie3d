using UnityEngine;

// Camera behind the starfighter (third person) or inside the cockpit (first person). Supports shake.
public class ChaseCamera : MonoBehaviour
{
    public PlayerShip target;
    public Vector3 offset = new Vector3(0f, 2.4f, -10.5f);
    public float baseFov = 62f;
    public float cockpitFov = 72f;
    [HideInInspector] public float extraFov;   // added during the hyperspace jump

    Camera cam;
    Quaternion look = Quaternion.identity;
    float shake;
    bool inCockpit;

    void Awake() => cam = GetComponent<Camera>();

    public void Shake(float strength) => shake = Mathf.Max(shake, strength);

    public void SetView(bool cockpit)
    {
        inCockpit = cockpit && target != null && target.cockpit != null;
        if (target != null) target.SetView(inCockpit);
        cam.nearClipPlane = inCockpit ? 0.03f : 0.3f;
        // keep the HUD just past the near plane so cockpit geometry never hides it
        foreach (var c in FindObjectsByType<Canvas>())
            if (c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceCamera && c.worldCamera == cam)
                c.planeDistance = cam.nearClipPlane + 0.01f;
    }

    void LateUpdate()
    {
        if (target == null) return;
        float dt = Time.deltaTime;
        shake = Mathf.MoveTowards(shake, 0f, dt * 2.5f);
        Vector3 jitter = Random.insideUnitSphere * shake * shake * 0.6f;

        if (inCockpit)
        {
            var eye = target.cockpit.pilotEye;
            transform.SetPositionAndRotation(eye.position + jitter * 0.3f, eye.rotation);
            cam.fieldOfView = Mathf.Min(150f, cockpitFov + Mathf.Min(target.speed - 30f, 40f) * 0.12f + extraFov);
            return;
        }

        // the camera sits behind the ship and looks where the mouse aims (War Thunder style),
        // so the crosshair stays near the screen centre and never hits the screen edge
        Vector3 p = target.transform.position;
        look = Quaternion.Slerp(look, target.AimRotation, 1f - Mathf.Exp(-10f * dt));
        Vector3 pos = p + look * offset;
        Vector3 focus = p + look * (Vector3.forward * 28f + Vector3.up * 0.6f);
        Quaternion rot = Quaternion.LookRotation(focus - pos, look * Vector3.up) * Quaternion.Euler(0f, 0f, target.Roll * 0.1f);
        transform.SetPositionAndRotation(pos + jitter, rot);
        cam.fieldOfView = Mathf.Min(150f, baseFov + Mathf.Min(target.speed - 30f, 40f) * 0.25f + extraFov);
    }
}
