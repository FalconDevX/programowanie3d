using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// Tutorial on level 1: a blue hologram of the squadron's flight officer in the bottom-right corner talks the
// player through the controls, one step at a time (each step waits until the player has tried it, or times out).
// The hologram is a scanned pilot bust with blend shapes (JawOpen, Smile, BrowsUp, BrowsDown) rendered by its
// own camera into a render texture. The jaw follows the voice clip's loudness (Resources/Tutorial/tut_01..);
// without a clip the mouth is animated from the subtitle text, syllable by syllable. TAB skips the tutorial.
public class Tutorial : MonoBehaviour
{
    enum Need { None, Steer, Throttle, Fire, Torpedo, Nitro }
    enum Mood { Neutral, Smile, Serious }

    struct Line
    {
        public string text; public Need need; public Mood mood;
        public Line(string t, Need n = Need.None, Mood m = Mood.Neutral) { text = t; need = n; mood = m; }
    }

    // the voice lines (ElevenLabs prompts for these are in Tools/tutorial_voice.md)
    static readonly Line[] Script =
    {
        new Line("Rookie, this is Lieutenant Nara Voss on the command channel. I'll talk you through your first run.", Need.None, Mood.Smile),
        new Line("Move your mouse to steer. Go on, swing the nose left and right.", Need.Steer),
        new Line("W opens the throttle, S brakes. Feel the difference.", Need.Throttle),
        new Line("Rocks ahead! Left mouse button or Space fires your lasers. Clear me a path.", Need.Fire, Mood.Serious),
        new Line("Right mouse or F launches a torpedo. Big rock, big boom.", Need.Torpedo, Mood.Smile),
        new Line("Those blue crystals charge your nitro. Hold Shift to burn it.", Need.Nitro),
        new Line("A and D roll the ship. Q fires a homing missile at the nearest target.", Need.None),
        new Line("You've got three shields. Grab the shield pickups to recharge them. Don't waste them.", Need.None, Mood.Serious),
        new Line("Gate B is marked on your HUD. Get there as fast as you can. Good luck, rookie!", Need.None, Mood.Smile),
    };

    const int HoloLayer = 30;
    const float CharsPerSecond = 15f;
    static readonly Vector3 StagePos = new Vector3(0f, -3000f, 0f);

    GameManager game;
    PlayerShip ship;
    CanvasGroup panel;
    Text subtitle;
    SkinnedMeshRenderer face;
    Transform bust;
    Material holo;
    RenderTexture rt;
    AudioSource voice;
    readonly float[] samples = new float[256];
    int jaw = -1, smile = -1, browsUp = -1, browsDown = -1;

    int step = -1;
    float lineTime, lineLength, waitTime, doneTime = -1f;
    bool spoken, satisfied;
    float mouseTravel;
    float jawW, smileW, browW, frownW, glitch, visible;
    float nextGlitch;
    AudioClip clip;

    public static Tutorial Create(GameManager g, PlayerShip p, RectTransform canvas, Font font)
    {
        var t = new GameObject("Tutorial").AddComponent<Tutorial>();
        t.game = g;
        t.ship = p;
        if (!t.BuildHologram()) { Destroy(t.gameObject); return null; }
        t.BuildUi(canvas, font);
        return t;
    }

    // ------------------------------------------------------------------ setup

    bool BuildHologram()
    {
        var model = Resources.Load<GameObject>("Pilot/PilotBust");
        var shader = Resources.Load<Shader>("Pilot/Hologram");
        if (model == null || shader == null) return false;

        var stage = new GameObject("Hologram Stage").transform;
        stage.SetParent(transform, false);
        stage.position = StagePos;
        bust = Instantiate(model, stage).transform;
        bust.localPosition = Vector3.zero;
        face = bust.GetComponentInChildren<SkinnedMeshRenderer>();
        Renderer r = face;
        if (r == null) r = bust.GetComponentInChildren<MeshRenderer>();
        if (r == null) return false;
        holo = new Material(shader) { name = "Hologram" };
        holo.SetTexture("_MainTex", Resources.Load<Texture2D>("Pilot/PilotBust_Albedo"));
        r.sharedMaterial = holo;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        if (face != null)
        {
            face.updateWhenOffscreen = true;
            var m = face.sharedMesh;
            jaw = m.GetBlendShapeIndex("JawOpen");
            smile = m.GetBlendShapeIndex("Smile");
            browsUp = m.GetBlendShapeIndex("BrowsUp");
            browsDown = m.GetBlendShapeIndex("BrowsDown");
        }
        foreach (var t in bust.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = HoloLayer;

        // which way does the face look? - towards the mouth (the vertices the JawOpen shape moves)
        // bounds from the mesh itself (a skinned renderer's bounds are not reliable before its first update)
        Bounds b = r.bounds;
        var meshFilter = r.GetComponent<MeshFilter>();
        Mesh src = face != null ? face.sharedMesh : meshFilter != null ? meshFilter.sharedMesh : null;
        if (src != null)
        {
            var mb = src.bounds;
            var m = r.transform.localToWorldMatrix;
            b = new Bounds(m.MultiplyPoint3x4(mb.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
                b.Encapsulate(m.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
        }
        Vector3 fwd = Vector3.forward;
        if (face != null && jaw >= 0 && face.sharedMesh.isReadable)
        {
            var mesh = face.sharedMesh;
            var verts = mesh.vertices;
            var delta = new Vector3[verts.Length];
            mesh.GetBlendShapeFrameVertices(jaw, mesh.GetBlendShapeFrameCount(jaw) - 1, delta, null, null);
            Vector3 sum = Vector3.zero; int n = 0;
            for (int i = 0; i < verts.Length; i++)
                if (delta[i].sqrMagnitude > 1e-9f) { sum += verts[i]; n++; }
            if (n > 0)
            {
                Vector3 mouth = r.transform.TransformPoint(sum / n);
                Vector3 d = mouth - b.center; d.y = 0f;
                if (d.sqrMagnitude > 1e-8f) fwd = d.normalized;
            }
        }

        // camera in front of the bust, slightly from below - a transmission from the projector
        var camGo = new GameObject("Hologram Camera");
        camGo.transform.SetParent(stage, false);
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        cam.cullingMask = 1 << HoloLayer;
        cam.fieldOfView = 20f;
        cam.nearClipPlane = 0.01f;
        cam.farClipPlane = 1000f;
        rt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32) { name = "Hologram RT", antiAliasing = 4 };
        cam.targetTexture = rt;
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = false;
        data.renderShadows = false;
        float size = Mathf.Max(b.size.y, b.size.x) * 1.08f;
        float dist = size * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        Vector3 target = b.center + Vector3.up * b.size.y * 0.04f;
        camGo.transform.position = target + fwd * dist - Vector3.up * dist * 0.08f;
        camGo.transform.LookAt(target);

        // the game cameras must not see the hologram stage
        foreach (var c in Camera.allCameras) if (c != cam) c.cullingMask &= ~(1 << HoloLayer);

        voice = gameObject.AddComponent<AudioSource>();
        voice.playOnAwake = false;
        voice.spatialBlend = 0f;
        return true;
    }

    void BuildUi(RectTransform canvas, Font font)
    {
        var root = new GameObject("Transmission", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        root.SetParent(canvas, false);
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(1f, 0f);
        root.anchoredPosition = new Vector2(-36f, 70f);
        root.sizeDelta = new Vector2(300f, 330f);
        panel = root.GetComponent<CanvasGroup>();
        panel.alpha = 0f;
        panel.blocksRaycasts = false;

        var img = new GameObject("Hologram", typeof(RectTransform)).AddComponent<RawImage>();
        img.rectTransform.SetParent(root, false);
        img.rectTransform.anchorMin = img.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        img.rectTransform.pivot = new Vector2(0.5f, 0f);
        img.rectTransform.sizeDelta = new Vector2(300f, 300f);
        img.rectTransform.anchoredPosition = new Vector2(0f, 20f);
        img.texture = rt;
        img.raycastTarget = false;

        var name = Label(root, font, "LT. NARA VOSS  ·  FLIGHT CONTROL", 17, new Color(0.55f, 0.85f, 1f, 0.9f), TextAnchor.LowerCenter);
        name.rectTransform.anchorMin = name.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        name.rectTransform.sizeDelta = new Vector2(360f, 24f);
        name.rectTransform.anchoredPosition = new Vector2(0f, 8f);

        subtitle = Label(root, font, "", 24, new Color(0.82f, 0.94f, 1f, 1f), TextAnchor.LowerRight);
        subtitle.rectTransform.anchorMin = subtitle.rectTransform.anchorMax = new Vector2(0f, 0f);
        subtitle.rectTransform.pivot = new Vector2(1f, 0f);
        subtitle.rectTransform.sizeDelta = new Vector2(560f, 200f);
        subtitle.rectTransform.anchoredPosition = new Vector2(-14f, 40f);
        subtitle.horizontalOverflow = HorizontalWrapMode.Wrap;
        var sh = subtitle.gameObject.AddComponent<Shadow>();
        sh.effectColor = new Color(0f, 0.05f, 0.1f, 0.9f);
        sh.effectDistance = new Vector2(2f, -2f);

        var hint = Label(root, font, "TAB  skip tutorial", 16, new Color(0.55f, 0.75f, 0.9f, 0.55f), TextAnchor.LowerRight);
        hint.rectTransform.anchorMin = hint.rectTransform.anchorMax = new Vector2(0f, 0f);
        hint.rectTransform.pivot = new Vector2(1f, 0f);
        hint.rectTransform.sizeDelta = new Vector2(300f, 22f);
        hint.rectTransform.anchoredPosition = new Vector2(-14f, 14f);
    }

    static Text Label(Transform parent, Font font, string s, int size, Color c, TextAnchor a)
    {
        var t = new GameObject("Text", typeof(RectTransform)).AddComponent<Text>();
        t.rectTransform.SetParent(parent, false);
        t.font = font;
        t.fontSize = size;
        t.color = c;
        t.alignment = a;
        t.text = s;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }

    void OnDestroy()
    {
        if (rt != null) rt.Release();
    }

    // ------------------------------------------------------------------ flow

    void Update()
    {
        if (game == null) return;
        var kb = Keyboard.current;
        if (kb != null && kb.tabKey.wasPressedThisFrame && doneTime < 0f) Finish();

        bool live = game.State == GameManager.GameStateKind.Playing;
        if (game.State == GameManager.GameStateKind.Paused) { if (voice.isPlaying) voice.Pause(); return; }
        if (live && clip != null && !voice.isPlaying && spoken == false && voice.time > 0f) voice.UnPause();

        if (doneTime >= 0f)
        {
            visible = Mathf.MoveTowards(visible, 0f, Time.deltaTime * 1.5f);
            if (visible <= 0f && Time.time > doneTime + 1f) { Destroy(gameObject); return; }
        }
        else if (live)
        {
            visible = Mathf.MoveTowards(visible, 1f, Time.deltaTime * 2f);
            Track();
            if (step < 0) Next();
            else
            {
                lineTime += Time.deltaTime;
                if (!spoken && lineTime >= lineLength) { spoken = true; waitTime = 0f; }
                if (spoken)
                {
                    waitTime += Time.deltaTime;
                    bool need = Script[step].need != Need.None;
                    if ((!need && waitTime > 1.2f) || (need && satisfied && waitTime > 0.6f) || waitTime > 12f) Next();
                }
            }
        }
        else if (game.State != GameManager.GameStateKind.Countdown) Finish();

        Animate();
    }

    void Next()
    {
        step++;
        if (step >= Script.Length) { Finish(); return; }
        var line = Script[step];
        lineTime = 0f;
        spoken = false;
        satisfied = false;
        mouseTravel = 0f;
        clip = Resources.Load<AudioClip>($"Tutorial/tut_{step + 1:00}");
        lineLength = clip != null ? clip.length + 0.3f : line.text.Length / CharsPerSecond + 0.5f;
        if (clip != null)
        {
            voice.clip = clip;
            voice.volume = Settings.SfxVolume;
            voice.Play();
        }
        else voice.Stop();
        glitch = 1f;
    }

    void Finish()
    {
        if (doneTime >= 0f) return;
        doneTime = Time.time;
        if (voice != null) voice.Stop();
        PlayerPrefs.SetInt("tutorial_seen", 1);
    }

    // has the player tried what the current line asks for?
    void Track()
    {
        if (step < 0 || step >= Script.Length) return;
        var kb = Keyboard.current;
        var mouse = Mouse.current;
        if (mouse != null) mouseTravel += mouse.delta.ReadValue().magnitude;
        switch (Script[step].need)
        {
            case Need.Steer: satisfied |= mouseTravel > 900f; break;
            case Need.Throttle: satisfied |= kb != null && (kb.wKey.isPressed || kb.sKey.isPressed); break;
            case Need.Fire: satisfied |= (mouse != null && mouse.leftButton.isPressed) || (kb != null && kb.spaceKey.isPressed); break;
            case Need.Torpedo: satisfied |= (mouse != null && mouse.rightButton.wasPressedThisFrame) || (kb != null && kb.fKey.wasPressedThisFrame); break;
            case Need.Nitro: satisfied |= kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed); break;
        }
    }

    // ------------------------------------------------------------------ face and hologram

    void Animate()
    {
        float dt = Time.deltaTime;
        panel.alpha = Mathf.SmoothStep(0f, 1f, visible);

        // subtitle types out with the speech
        if (step >= 0 && step < Script.Length)
        {
            string text = Script[step].text;
            float speak = clip != null ? clip.length : text.Length / CharsPerSecond;
            int shown = Mathf.Clamp(Mathf.CeilToInt(lineTime / Mathf.Max(0.1f, speak) * text.Length), 0, text.Length);
            subtitle.text = text.Substring(0, shown);
        }

        // mouth
        float target = 0f;
        bool talking = step >= 0 && step < Script.Length && !spoken && doneTime < 0f;
        if (talking)
        {
            if (clip != null && voice.isPlaying)
            {
                voice.GetOutputData(samples, 0);
                float sum = 0f;
                foreach (var s in samples) sum += s * s;
                float rms = Mathf.Sqrt(sum / samples.Length);
                target = Mathf.Clamp01((rms - 0.012f) * 9f);
            }
            else if (clip == null)
            {
                string text = Script[step].text;
                float pos = lineTime * CharsPerSecond;
                int i = Mathf.FloorToInt(pos);
                if (i < text.Length)
                {
                    char c = char.ToLowerInvariant(text[i]);
                    float open = "aeiouy".IndexOf(c) >= 0 ? 0.75f + 0.25f * Mathf.PerlinNoise(i * 0.7f, 0.3f)
                               : char.IsLetter(c) ? 0.22f : 0f;
                    // syllable pulse inside the character
                    target = open * Mathf.Sin(Mathf.Clamp01(pos - i) * Mathf.PI) * 1.15f;
                }
            }
        }
        jawW = Mathf.Lerp(jawW, target, 1f - Mathf.Exp(-(target > jawW ? 30f : 18f) * dt));

        var mood = step >= 0 && step < Script.Length ? Script[step].mood : Mood.Neutral;
        smileW = Mathf.Lerp(smileW, mood == Mood.Smile ? 0.8f : 0.1f, 1f - Mathf.Exp(-3f * dt));
        frownW = Mathf.Lerp(frownW, mood == Mood.Serious ? 0.9f : 0f, 1f - Mathf.Exp(-3f * dt));
        // brows lift on emphasis (loud moments) and now and then while talking
        float lift = talking ? Mathf.Clamp01(jawW * 1.2f - 0.5f) + (Mathf.PerlinNoise(Time.time * 0.8f, 5f) > 0.7f ? 0.6f : 0f) : 0f;
        browW = Mathf.Lerp(browW, lift, 1f - Mathf.Exp(-6f * dt));

        if (face != null)
        {
            if (jaw >= 0) face.SetBlendShapeWeight(jaw, jawW * 100f);
            if (smile >= 0) face.SetBlendShapeWeight(smile, smileW * 100f);
            if (browsUp >= 0) face.SetBlendShapeWeight(browsUp, browW * 100f);
            if (browsDown >= 0) face.SetBlendShapeWeight(browsDown, frownW * (1f - browW) * 100f);
        }

        // head: slow drift, little nods while talking
        float t = Time.time;
        float nod = talking ? Mathf.Sin(t * 5.3f) * jawW * 1.6f : 0f;
        bust.localRotation = Quaternion.Euler(Mathf.Sin(t * 0.7f) * 1.2f + nod, Mathf.Sin(t * 0.43f) * 4f, Mathf.Sin(t * 0.31f) * 1.5f);

        // signal glitches: on every new line and at random moments
        if (Time.time > nextGlitch) { glitch = Mathf.Max(glitch, Random.Range(0.4f, 1f)); nextGlitch = Time.time + Random.Range(2.5f, 7f); }
        glitch = Mathf.MoveTowards(glitch, 0f, dt * 3.5f);
        holo.SetFloat("_Glitch", glitch);
    }
}
