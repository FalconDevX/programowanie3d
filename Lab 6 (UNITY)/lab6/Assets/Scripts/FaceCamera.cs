using UnityEngine;

// Keeps a flat icon turned towards the camera and pushed a little towards it from its parent's centre,
// so it shows on the front of the object (the fuel symbol on a nitro crystal).
public class FaceCamera : MonoBehaviour
{
    public float offset = 0.5f;   // towards the camera, in the parent's units
    Camera cam;

    void LateUpdate()
    {
        if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;
        if (cam == null || transform.parent == null) return;
        Vector3 c = transform.parent.position;
        Vector3 to = cam.transform.position - c;
        if (to.sqrMagnitude < 1e-4f) return;
        transform.position = c + to.normalized * offset * transform.parent.lossyScale.x;
        transform.rotation = Quaternion.LookRotation(-to.normalized, cam.transform.up);
    }
}
