using UnityEngine;

// Static asteroid (only spins slowly). radius = collision radius in metres.
public class Asteroid : MonoBehaviour
{
    public float radius = 1f;
    public float HitRadius { get; private set; } = 1f;
    public float BoundRadius { get; private set; } = 1f;   // the rock's longest half-axis (spacing between rocks)
    public int health = 1;
    public bool background;        // decoration outside the flight corridor (no collisions)
    public Vector3 spin;           // degrees / s
    [System.NonSerialized] public int poolIndex = -1;   // field rock from the pool (-1 = one-off, destroyed normally)
    LODGroup lod;

    void Awake()
    {
        lod = GetComponent<LODGroup>();
        // rocks don't cast shadows: the shadow maps only reach ~160-260 m, so rock-on-rock shadows used to pop in
        // as you flew closer - without them every rock is lit the same at any distance (the ship still casts)
        foreach (var r in GetComponentsInChildren<Renderer>(true))
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    // scenery rocks outside the flight tube: always the crudest mesh (they are far / never touched)
    public void SetScenery(bool scenery)
    {
        if (lod != null) lod.ForceLOD(scenery ? 2 : -1);
        enabled = !scenery;   // far scenery doesn't need its slow spin - thousands of Update calls saved
    }
    float appear;
    Vector3 targetScale;

    public void Init(float r, bool decoration)
    {
        radius = r * 0.85f;        // the mesh is irregular - collision slightly smaller than the outline
        background = decoration;
        health = Mathf.CeilToInt(r * 1.3f);
        spin = Random.insideUnitSphere * Random.Range(5f, 30f) / Mathf.Max(1f, r * 0.5f);
        transform.rotation = Random.rotation;
        targetScale = Vector3.one * r * Random.Range(0.9f, 1.1f);
        // varied proportions: chunky blocks, flattened slabs and long shards
        targetScale.x *= Random.Range(0.8f, 1.35f);
        targetScale.y *= Random.Range(0.65f, 1.1f);
        transform.localScale = Vector3.zero;
        appear = 0f;
        // shots test against the rock's real (stretched) size; ramming keeps the slightly smaller radius
        HitRadius = (targetScale.x + targetScale.y + targetScale.z) / 3f * 0.95f;
        BoundRadius = Mathf.Max(targetScale.x, Mathf.Max(targetScale.y, targetScale.z));
    }

    public void ShowInstantly()
    {
        appear = 1f;
        transform.localScale = targetScale;
    }

    void Update()
    {
        transform.Rotate(spin * Time.deltaTime, Space.Self);
        if (appear < 1f)
        {
            appear = Mathf.Min(1f, appear + Time.deltaTime * 1.5f);
            transform.localScale = targetScale * Mathf.SmoothStep(0f, 1f, appear);
        }
    }
}
