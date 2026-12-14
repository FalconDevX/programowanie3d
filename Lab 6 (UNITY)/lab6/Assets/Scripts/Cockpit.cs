using UnityEngine;
using UnityEngine.UI;

// First-person cockpit (imported X-wing cockpit model) with glowing extras: holographic instrument displays,
// glowing lamps and a TARGET warning light. The prefab origin is the pilot's eye, looking along +Z.
public class Cockpit : MonoBehaviour
{
    public Transform pilotEye;
    public bool invertHorizon;              // in case the roll sign is reversed
    public float fullBarSpeed = 80f;        // m/s for a full speed bar

    [Header("Displays")]
    public Text speedText, shieldsText, scoreText, progressText, targetText;
    public RectTransform speedBar, progressBar, horizon;
    public Graphic[] displayGraphics;       // everything on the displays (flash red on hit)

    [Header("Lights")]
    public Renderer[] lampGlows;            // glow sprites over the model's lamps
    public float[] lampBlinkRates;          // Hz, 0 = steady
    public Renderer targetLamp;             // lights up red when a target is in the line of fire
    public Light interiorLight;
    public Transform shakeRoot;             // the model + displays, shaken on hit

    [Header("Hit")]
    public float hitDuration = 0.5f;
    public float shakeStrength = 0.006f;

    static readonly int ColorId = Shader.PropertyToID("_Color");
    MaterialPropertyBlock mpb;
    Color[] lampBase;
    Color[] displayBase;
    Color targetBase;
    float hitTime = -10f;
    bool target;
    int lastSpeed = -1, lastShields = -1, lastScore = -1, lastProgress = -1;
    Vector3 shakeRest;

    void Awake()
    {
        mpb = new MaterialPropertyBlock();
        lampBase = new Color[lampGlows.Length];
        for (int i = 0; i < lampGlows.Length; i++)
            lampBase[i] = lampGlows[i] ? lampGlows[i].sharedMaterial.GetColor(ColorId) : Color.white;
        if (targetLamp) targetBase = targetLamp.sharedMaterial.GetColor(ColorId);
        displayBase = new Color[displayGraphics.Length];
        for (int i = 0; i < displayGraphics.Length; i++) displayBase[i] = displayGraphics[i] ? displayGraphics[i].color : Color.white;
        if (shakeRoot) shakeRest = shakeRoot.localPosition;
        RemoveRedLamps();
        CanopyGlass.Attach(transform, pilotEye);   // worn, scratched glass (ULTRA)
    }

    // The red lamps (their glow sprites and the model's own red lamp meshes) were distracting - switch them off
    void RemoveRedLamps()
    {
        for (int i = 0; i < lampGlows.Length; i++)
        {
            var c = lampBase[i];
            if (lampGlows[i] && c.r > 0.3f && c.r > (c.g + c.b) * 2f)
            {
                lampGlows[i].gameObject.SetActive(false);
                lampGlows[i] = null;
            }
        }
        if (targetLamp) { targetLamp.gameObject.SetActive(false); targetLamp = null; }
        foreach (var r in GetComponentsInChildren<Renderer>(true))
            foreach (var m in r.sharedMaterials)
                if (m != null && (m.name.ToLower().Contains("redlight") || m.name.Contains("DimRedLamp")))
                {
                    r.enabled = false;
                    break;
                }
    }

    public void UpdateInstruments(float speed, int shields, int maxShields, float progress, int score, bool targetInLine, float roll)
    {
        target = targetInLine;
        int sp = Mathf.RoundToInt(speed);
        if (sp != lastSpeed && speedText) { speedText.text = $"{sp} M/S"; lastSpeed = sp; }
        if (shields != lastShields && shieldsText)
        {
            shieldsText.text = $"SHIELDS {Mathf.Max(0, shields)}/{maxShields}";
            lastShields = shields;
        }
        if (score != lastScore && scoreText) { scoreText.text = score.ToString("000000"); lastScore = score; }
        int pr = Mathf.RoundToInt(progress * 100f);
        if (pr != lastProgress && progressText) { progressText.text = $"ROUTE {pr}%"; lastProgress = pr; }
        if (speedBar) speedBar.anchorMax = new Vector2(Mathf.Clamp01(speed / fullBarSpeed), 1f);
        if (progressBar) progressBar.anchorMax = new Vector2(Mathf.Clamp01(progress), 1f);
        if (horizon) horizon.localRotation = Quaternion.Euler(0f, 0f, invertHorizon ? roll : -roll);
        if (targetText) targetText.text = targetInLine ? "TARGET" : "";
    }

    public void OnHit() => hitTime = Time.unscaledTime;

    void Update()
    {
        if (mpb == null) mpb = new MaterialPropertyBlock();   // (lost on a script reload during play)
        float t = Time.unscaledTime;
        float hit = Mathf.Clamp01(1f - (t - hitTime) / hitDuration);

        for (int i = 0; i < lampGlows.Length; i++)
        {
            if (!lampGlows[i]) continue;
            float rate = i < lampBlinkRates.Length ? lampBlinkRates[i] : 0f;
            float k = rate > 0f ? (Mathf.Repeat(t * rate + i * 0.37f, 1f) < 0.55f ? 1f : 0.15f) : 1f;
            lampGlows[i].GetPropertyBlock(mpb);
            mpb.SetColor(ColorId, Color.Lerp(lampBase[i] * k, new Color(4f, 0.4f, 0.3f), hit));
            lampGlows[i].SetPropertyBlock(mpb);
        }
        if (targetLamp)
        {
            float k = target ? (Mathf.Repeat(t * 6f, 1f) < 0.5f ? 1f : 0.35f) : 0.06f;
            targetLamp.GetPropertyBlock(mpb);
            mpb.SetColor(ColorId, targetBase * Mathf.Max(k, hit));
            targetLamp.SetPropertyBlock(mpb);
        }
        for (int i = 0; i < displayGraphics.Length; i++)
            if (displayGraphics[i]) displayGraphics[i].color = Color.Lerp(displayBase[i], new Color(1f, 0.3f, 0.25f, displayBase[i].a), hit);
        if (interiorLight) interiorLight.color = Color.Lerp(new Color(0.75f, 0.85f, 1f), new Color(1f, 0.3f, 0.2f), hit);
        if (shakeRoot) shakeRoot.localPosition = shakeRest + Random.insideUnitSphere * shakeStrength * hit;
    }
}
