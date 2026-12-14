using UnityEngine;

// Camera behind the starfighter (third person) or inside the cockpit (first person). Supports shake.
public class ChaseCamera : MonoBehaviour
{
    public PlayerShip target;
    public Vector3 offset = new Vector3(0f, 2.4f, -10.5f);
    public float baseFov = 62f;
    public float cockpitFov = 72f;
    public Vector3 cockpitEyeOffset = new Vector3(0f, 0.18f, -0.06f);   // raised above the panels for a clearer view
    public float cockpitPitchDown = 3f;                                   // slight tilt so the gauges stay at the bottom edge
    [HideInInspector] public float extraFov;   // added during the hyperspace jump

    Camera cam;
    Quaternion look = Quaternion.identity;
    float shake;
    bool inCockpit;
    bool deathCam;
    Vector3 deathPos;

    void Awake() => cam = GetComponent<Camera>();

    public void Shake(float strength) { if (!frozen) shake = Mathf.Max(shake, strength); }

    // stops following the ship and shaking (end of level: the camera stays still behind the menu)
    [HideInInspector] public bool frozen;
    public void Freeze()
    {
        frozen = true;
        shake = 0f;
        extraFov = 0f;
        cam.fieldOfView = inCockpit ? cockpitFov : baseFov;
        transform.rotation = Quaternion.LookRotation(transform.forward, Vector3.up);
    }

    public void SetView(bool cockpit)
    {
        inCockpit = cockpit && target != null && target.cockpit != null;
        if (target != null) target.SetView(inCockpit);
        SoundManager.Muffle(inCockpit);
        cam.nearClipPlane = inCockpit ? 0.03f : 0.3f;
        // keep the HUD just past the near plane so cockpit geometry never hides it
        foreach (var c in FindObjectsByType<Canvas>())
            if (c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceCamera && c.worldCamera == cam)
                c.planeDistance = cam.nearClipPlane + 0.01f;
    }

    void LateUpdate()
    {
        if (target == null || frozen) return;
        float dt = Time.deltaTime;
        shake = Mathf.MoveTowards(shake, 0f, dt * 2.5f);
        Vector3 jitter = Random.insideUnitSphere * shake * shake * 0.6f;

        // death cam: stay behind, drift back and up, and watch the wreck explode from a distance
        if (target.IsDestroyed)
        {
            if (!deathCam)
            {
                deathCam = true;
                deathPos = transform.position - (target.transform.position - transform.position).normalized * 6f;
            }
            Vector3 away = (deathPos - target.transform.position).normalized;
            deathPos += (away * 7f + transform.up * 2f) * dt;
            transform.SetPositionAndRotation(deathPos + jitter,
                Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(target.transform.position - deathPos, transform.up), 1f - Mathf.Exp(-3f * dt)));
            cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, baseFov, 1f - Mathf.Exp(-2f * dt));
            return;
        }

        if (inCockpit)
        {
            var eye = target.cockpit.pilotEye;
            transform.SetPositionAndRotation(eye.TransformPoint(cockpitEyeOffset) + jitter * 0.3f,
                                             eye.rotation * Quaternion.Euler(cockpitPitchDown, 0f, 0f));
            cam.fieldOfView = Mathf.Min(150f, cockpitFov + Mathf.Min(target.speed - 30f, 40f) * 0.12f + extraFov);
            return;
        }

        // the camera sits behind the ship and looks where the mouse aims (War Thunder style),
        // so the crosshair stays near the screen centre and never hits the screen edge
        Vector3 p = target.transform.position;
        // follows the ship's full orientation (it rolls with you) with a slight lag, so turns are felt
        look = Quaternion.Slerp(look, target.Heading, 1f - Mathf.Exp(-7f * dt));
        // pull back a bit on the afterburner
        float pull = target.Boosting ? 1.8f : 0f;
        Vector3 pos = p + look * (offset + new Vector3(0f, 0f, -pull));
        Vector3 focus = p + look * (Vector3.forward * 28f + Vector3.up * 0.6f);
        Quaternion rot = Quaternion.LookRotation(focus - pos, look * Vector3.up);
        transform.SetPositionAndRotation(pos + jitter, rot);
        cam.fieldOfView = Mathf.Min(150f, baseFov + Mathf.Min(target.speed - 30f, 40f) * 0.25f + extraFov);
    }
}
