using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// Training mission (menu > TRAINING): a blue hologram of the squadron's flight officer in the bottom-right corner
// talks the player through the controls. The sector is empty - every practice rock, crystal, drone and finally
// gate B is put in front of the player only AFTER she has explained it, and the next lesson starts only once the
// player has done what she asked (missed targets are sent again).
// The hologram is a scanned pilot bust with blend shapes (JawOpen, Smile, BrowsUp, BrowsDown) rendered by its
// own camera into a render texture. The jaw follows the voice clip's loudness (Resources/Tutorial/tut_01..);
// without a clip the mouth is animated from the subtitle text, syllable by syllable. TAB skips the tutorial.
public class Tutorial : MonoBehaviour
{
    enum Need { None, Steer, Throttle, Rocks, Torpedo, Nitro, Drones, Shield, Gate }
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
        new Line("Rocks ahead! Left mouse button or Space fires your lasers. Clear me a path.", Need.Rocks, Mood.Serious),
        new Line("Right mouse or F launches a torpedo. Big rock, big boom.", Need.Torpedo, Mood.Smile),
        new Line("Those blue crystals charge your nitro. Hold Shift to burn it.", Need.Nitro),
        new Line("A and D roll the ship. Q fires a homing missile at the nearest target.", Need.Drones, Mood.Serious),
        new Line("You've got three shields. Grab the shield pickups to recharge them. Don't waste them.", Need.Shield, Mood.Serious),
        new Line("Gate B is marked on your HUD. Get there as fast as you can. Good luck, rookie!", Need.Gate, Mood.Smile),
    };

    const int HoloLayer = 30;
    const float BeamHeight = 0.17f;   // gap between the projector and the bottom of the figure
    const float CharsPerSecond = 15f;
    static readonly Vector3 StagePos = new Vector3(0f, -3000f, 0f);

    GameManager game;
    PlayerShip ship;
    FieldSpawner field;
    readonly List<Object> targets = new List<Object>();   // what the current lesson put out there
    int targetsAtStart;
    bool usedNitro;
    CanvasGroup panel;
    Text subtitle;
    SkinnedMeshRenderer face;
    Transform bust;
    Material holo;
    RenderTexture rt;
    RectTransform holoImage;
    Material beamMat;
    float glitchUntil, nextBandGlitch;
    Vector4 band, band2;
    float figureTop;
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

    public static Tutorial Create(GameManager g, PlayerShip p, FieldSpawner f, RectTransform canvas, Font font)
    {
        var t = new GameObject("Tutorial").AddComponent<Tutorial>();
        t.game = g;
        t.ship = p;
        t.field = f;
        // no invisible flight tube in the training sector - it held the ship back at its edge, which felt like
        // the steering locking up; the lessons are placed ahead of the ship wherever it flies
        if (f != null) f.TunnelEnabled = false;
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
        bust.localPosition = new Vector3(0f, BeamHeight, 0f);   // floats above the projector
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
                // the model's front is one of its local axes - snap to it so she faces the viewer squarely
                if (d.sqrMagnitude > 1e-8f) fwd = Mathf.Abs(d.x) > Mathf.Abs(d.z) ? new Vector3(Mathf.Sign(d.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(d.z));
            }
        }

        Projector(stage, b, fwd);
        b.Encapsulate(StagePos + new Vector3(-0.09f, 0f, 0f));
        b.Encapsulate(StagePos + new Vector3(0.09f, 0f, 0f));

        // camera in front of the figure, a touch from above - like looking at a holo-table
        var camGo = new GameObject("Hologram Camera");
        camGo.transform.SetParent(stage, false);
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        cam.cullingMask = 1 << HoloLayer;
        cam.fieldOfView = 20f;
        cam.nearClipPlane = 0.01f;
        cam.farClipPlane = 1000f;
        rt = new RenderTexture(512, 704, 24, RenderTextureFormat.ARGB32) { name = "Hologram RT", antiAliasing = 4 };
        cam.targetTexture = rt;
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = false;
        data.renderShadows = false;
        cam.aspect = 512f / 704f;
        float size = Mathf.Max(b.size.y, b.size.x / cam.aspect) * 1.2f;   // room for the head's sway / nods
        float dist = size * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        Vector3 target = b.center;
        camGo.transform.position = target + fwd * dist + Vector3.up * dist * 0.02f;
        camGo.transform.LookAt(target);

        // no light shafts in the hologram's own picture (they would light up its whole background)
        holoCam = cam;
        UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += BeforeCamera;
        UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += AfterCamera;

        // the game cameras must not see the hologram stage
        foreach (var c in Camera.allCameras) if (c != cam) c.cullingMask &= ~(1 << HoloLayer);

        voice = gameObject.AddComponent<AudioSource>();
        voice.playOnAwake = false;
        voice.spatialBlend = 0f;
        return true;
    }

    Vector4 RandomBand()
    {
        float y = Random.Range(0.02f, figureTop);          // object space of the figure (0 = bottom)
        float h = Random.Range(0.003f, 0.03f);
        float shift = Random.Range(0.008f, 0.035f) * (Random.value < 0.5f ? -1f : 1f);
        return new Vector4(y, h, shift, 1f);
    }

    // projection under the figure: no device, just light - a blazing point at the bottom edge and a cone of
    // light (with brighter streaks inside) widening up to the figure it builds
    void Projector(Transform stage, Bounds figure, Vector3 fwd)
    {
        figureTop = figure.size.y;
        var beamShader = Resources.Load<Shader>("Pilot/HoloBeam");
        if (beamShader == null) return;

        beamMat = new Material(beamShader) { name = "Projector Beam" };
        beamMat.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);   // light over the figure
        beamMat.mainTexture = BeamTexture();
        float top = BeamHeight + 0.01f;
        float rTop = Mathf.Min(figure.extents.x, 0.2f) * 0.55f;
        // many nested layers, each with its streaks turned differently - a dense fan of thin rays
        float[] radius = { 1f, 0.86f, 0.72f, 0.58f, 0.44f, 0.3f, 0.16f };
        for (int i = 0; i < radius.Length; i++)
            Cone(stage, "Beam " + i, beamMat, 0f, 0.002f + 0.004f * radius[i], rTop * radius[i], top, 0.55f + 0.25f * (1f - radius[i]), i * 0.137f);

        RayFan(stage, beamShader, fwd, rTop, top);

        var glowMat = new Material(beamShader) { name = "Projector Glow" };
        glowMat.mainTexture = GlowTexture();
        glowMat.SetColor("_Color", new Color(0.6f, 0.95f, 1.3f, 1f));
        var g = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(g.GetComponent<Collider>());
        g.name = "Emitter Glow";
        g.transform.SetParent(stage, false);
        g.transform.localPosition = new Vector3(0f, 0.004f, 0.01f);
        g.transform.localScale = Vector3.one * 0.05f;
        g.GetComponent<MeshRenderer>().sharedMaterial = glowMat;
        g.layer = HoloLayer;
        glowQuad = g.transform;
    }

    Transform glowQuad;

    // a fan of thin light rays from the emitter up into the figure, in the plane facing the camera;
    // each ray has its own width and brightness and flickers on its own
    Mesh rayMesh;
    Color[] rayColors;
    float[] rayBase, raySeed;
    float rayLevel = 1f;   // all rays fade with the hologram

    void RayFan(Transform stage, Shader shader, Vector3 fwd, float rTop, float top)
    {
        const int N = 96;
        Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
        var v = new Vector3[N * 4];
        var uv = new Vector2[N * 4];
        rayColors = new Color[N * 4];
        rayBase = new float[N];
        raySeed = new float[N];
        var tri = new int[N * 6];
        for (int i = 0; i < N; i++)
        {
            float t = (i + Random.Range(-0.4f, 0.4f)) / (N - 1f) * 2f - 1f;          // -1..1 across the fan
            float x = t * rTop * 2.1f;
            float yTop = top + Random.Range(0.02f, 0.14f);                              // some reach well into the figure
            float w0 = Random.Range(0.0004f, 0.0012f), w1 = Random.Range(0.002f, 0.01f);
            Vector3 b = Vector3.up * 0.003f + right * Random.Range(-0.002f, 0.002f);
            Vector3 e = Vector3.up * yTop + right * x;
            Vector3 dir = (e - b).normalized;
            Vector3 side = Vector3.Cross(dir, fwd).normalized;
            int o = i * 4;
            v[o] = b - side * w0; v[o + 1] = b + side * w0; v[o + 2] = e - side * w1; v[o + 3] = e + side * w1;
            uv[o] = new Vector2(0, 0); uv[o + 1] = new Vector2(1, 0); uv[o + 2] = new Vector2(0, 1); uv[o + 3] = new Vector2(1, 1);
            rayBase[i] = Random.Range(0.35f, 1f) * (1f - 0.35f * Mathf.Abs(t));
            raySeed[i] = Random.Range(0f, 100f);
            int q = i * 6;
            tri[q] = o; tri[q + 1] = o + 2; tri[q + 2] = o + 1; tri[q + 3] = o + 1; tri[q + 4] = o + 2; tri[q + 5] = o + 3;
        }
        rayMesh = new Mesh { name = "Ray Fan", vertices = v, uv = uv, triangles = tri };
        rayMesh.colors = rayColors;
        rayMesh.RecalculateBounds();
        var go = new GameObject("Ray Fan");
        go.transform.SetParent(stage, false);
        go.AddComponent<MeshFilter>().sharedMesh = rayMesh;
        var r = go.AddComponent<MeshRenderer>();
        var m = new Material(shader) { name = "Ray Fan" };
        m.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);   // the rays shine over the figure
        m.renderQueue = 3100;
        m.mainTexture = RayTexture();
        m.SetColor("_Color", new Color(0.8f, 1.9f, 3f, 1f));
        r.sharedMaterial = m;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        go.layer = HoloLayer;
        UpdateRays(0f, false);
    }

    void UpdateRays(float time, bool glitching)
    {
        if (rayMesh == null) return;
        for (int i = 0; i < rayBase.Length; i++)
        {
            float f = rayBase[i] * rayLevel * (0.55f + 0.45f * Mathf.PerlinNoise(time * 6f + raySeed[i], raySeed[i]));
            if (glitching && ((int)(raySeed[i] * 10f + time * 30f) % 3 == 0)) f *= 0.2f;
            var c = new Color(1f, 1f, 1f, f);
            int o = i * 4;
            rayColors[o] = rayColors[o + 1] = rayColors[o + 2] = rayColors[o + 3] = c;
        }
        rayMesh.colors = rayColors;
    }

    static Texture2D RayTexture()
    {
        const int W = 16, H = 128;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float u = x / (W - 1f) * 2f - 1f, v = y / (H - 1f);
                float c = Mathf.Exp(-u * u * 6f) * (0.25f + 0.75f * Mathf.Pow(1f - v, 1.5f)) * Mathf.SmoothStep(0f, 1f, (1f - v) / 0.25f);
                px[y * W + x] = new Color(c, c, c, 1f);
            }
        tex.SetPixels(px);
        tex.Apply(true);
        return tex;
    }

    // open cone from the emitter up to the figure; vertex alpha = brightness multiplier
    static void Cone(Transform parent, string name, Material m, float y0, float r0, float r1, float y1, float k, float uOffset = 0f)
    {
        const int Seg = 64;
        var v = new Vector3[(Seg + 1) * 2];
        var uv = new Vector2[v.Length];
        var col = new Color[v.Length];
        var tri = new int[Seg * 6];
        for (int i = 0; i <= Seg; i++)
        {
            float a = i / (float)Seg * Mathf.PI * 2f;
            var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            v[i * 2] = dir * r0 + Vector3.up * y0;
            v[i * 2 + 1] = dir * r1 + Vector3.up * y1;
            uv[i * 2] = new Vector2(i / (float)Seg * 2f + uOffset, 0f);
            uv[i * 2 + 1] = new Vector2(i / (float)Seg * 2f + uOffset, 1f);
            col[i * 2] = col[i * 2 + 1] = new Color(1f, 1f, 1f, k);
            if (i < Seg)
            {
                int o = i * 6, b = i * 2;
                tri[o] = b; tri[o + 1] = b + 1; tri[o + 2] = b + 2;
                tri[o + 3] = b + 2; tri[o + 4] = b + 1; tri[o + 5] = b + 3;
            }
        }
        var mesh = new Mesh { name = name, vertices = v, uv = uv, colors = col, triangles = tri };
        mesh.RecalculateBounds();
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = m;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        go.layer = HoloLayer;
    }

    // beam: bright at the emitter, fading upwards, with vertical streaks of light
    static Texture2D BeamTexture()
    {
        const int W = 256, H = 128;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat };
        var px = new Color[W * H];
        var rng = new System.Random(3);
        var streak = new float[W];
        for (int x = 0; x < W; x++) streak[x] = (float)rng.NextDouble();
        // thin, sharp rays: most texels dark, every few a bright line
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float v = y / (H - 1f);
                float s = 0.18f + 0.82f * Mathf.Pow(streak[x], 6f);
                float c = s * (0.12f + 0.9f * Mathf.Pow(1f - v, 2.2f)) * Mathf.SmoothStep(0f, 1f, (1f - v) / 0.15f);
                px[y * W + x] = new Color(c, c, c, 1f);
            }
        tex.SetPixels(px);
        tex.Apply(true);
        return tex;
    }

    static Texture2D GlowTexture()
    {
        const int S = 64;
        var tex = new Texture2D(S, S, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[S * S];
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float u = x / (S - 1f) * 2f - 1f, w = y / (S - 1f) * 2f - 1f, r = Mathf.Sqrt(u * u + w * w);
                float c = (Mathf.Exp(-r * r * 30f) * 2f + Mathf.Exp(-r * r * 5f) * 0.5f) * Mathf.Clamp01((1f - r) * 3f);
                px[y * S + x] = new Color(c, c, c, 1f);
            }
        tex.SetPixels(px);
        tex.Apply(true);
        return tex;
    }

    void BuildUi(RectTransform canvas, Font font)
    {
        var root = new GameObject("Transmission", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        root.SetParent(canvas, false);
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(1f, 0f);
        root.anchoredPosition = new Vector2(-36f, 70f);
        root.sizeDelta = new Vector2(300f, 440f);
        panel = root.GetComponent<CanvasGroup>();
        panel.alpha = 0f;
        panel.blocksRaycasts = false;

        var img = new GameObject("Hologram", typeof(RectTransform)).AddComponent<RawImage>();
        img.rectTransform.SetParent(root, false);
        img.rectTransform.anchorMin = img.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        img.rectTransform.pivot = new Vector2(0.5f, 0f);
        img.rectTransform.sizeDelta = new Vector2(300f, 412f);
        img.rectTransform.anchoredPosition = new Vector2(0f, 0f);
        img.texture = rt;
        img.raycastTarget = false;
        // additive: the render texture's black background disappears completely, the hologram is pure light
        var add = Resources.Load<Shader>("Pilot/HoloBeam");
        if (add != null) img.material = new Material(add) { name = "Hologram UI" };
        holoImage = img.rectTransform;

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

    Camera holoCam;
    Vector4 savedRays;
    static readonly int GodRaySun = Shader.PropertyToID("_GodRaySun");

    void BeforeCamera(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera c)
    {
        if (c != holoCam) return;
        savedRays = Shader.GetGlobalVector(GodRaySun);
        Shader.SetGlobalVector(GodRaySun, Vector4.zero);
    }

    void AfterCamera(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera c)
    {
        if (c == holoCam) Shader.SetGlobalVector(GodRaySun, savedRays);
    }

    void OnDestroy()
    {
        UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= BeforeCamera;
        UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= AfterCamera;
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
            visible = Mathf.MoveTowards(visible, 0f, Time.deltaTime * 0.7f);
            if (visible <= 0f && Time.time > doneTime + 1f) { Destroy(gameObject); return; }
        }
        else if (live)
        {
            visible = Mathf.MoveTowards(visible, 1f, Time.deltaTime * 0.6f);
            Track();
            if (step < 0) Next();
            else
            {
                lineTime += Time.deltaTime;
                if (!spoken && lineTime >= lineLength) { spoken = true; waitTime = 0f; Spawn(); }
                if (spoken)
                {
                    waitTime += Time.deltaTime;
                    bool need = Script[step].need != Need.None;
                    // talking-only lines move on by themselves; lessons wait until the player has done it
                    if ((!need && waitTime > 1.2f) || (need && satisfied && waitTime > 0.8f)) Next();
                    else if (need && !satisfied && AllGone() && targetsAtStart > 0) Spawn();   // missed them - send again
                }
            }
        }
        else if (game.State == GameManager.GameStateKind.Completed || game.State == GameManager.GameStateKind.Destroyed) Finish();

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
        usedNitro = false;
        targets.Clear();
        targetsAtStart = 0;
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

    // has the player done what the current lesson asks for?
    void Track()
    {
        if (step < 0 || step >= Script.Length) return;
        var kb = Keyboard.current;
        var mouse = Mouse.current;
        if (mouse != null) mouseTravel += mouse.delta.ReadValue().magnitude;
        if (!spoken) return;   // nothing counts before she has explained it
        switch (Script[step].need)
        {
            case Need.Steer: satisfied |= mouseTravel > 900f; break;
            case Need.Throttle: satisfied |= kb != null && (kb.wKey.isPressed || kb.sKey.isPressed); break;
            case Need.Rocks: satisfied |= Destroyed() >= 3; break;
            case Need.Torpedo: satisfied |= Destroyed() >= 1; break;
            case Need.Nitro:
                usedNitro |= ship != null && ship.Boosting;
                satisfied |= usedNitro && Destroyed() >= 1;   // collected at least one crystal and burnt nitro
                break;
            case Need.Drones: satisfied |= targetsAtStart > 0 && AllGone() && Destroyed() >= 1; break;
            case Need.Shield: satisfied |= Destroyed() >= 1; break;
            case Need.Gate: break;   // the game completes the mission when the ship flies through gate B
        }
    }

    // ---- lesson objects (placed ahead of the ship, inside the flight tube)

    int Destroyed()
    {
        int n = 0;
        foreach (var t in targets) if (t == null) n++;
        return n;
    }

    // all of them destroyed / collected, or left behind the ship
    bool AllGone()
    {
        if (ship == null) return false;
        Vector3 p = ship.transform.position;
        Vector3 f = ship.Velocity.sqrMagnitude > 1f ? ship.Velocity.normalized : Vector3.forward;
        foreach (var t in targets)
        {
            var c = t as Component;
            if (c != null && Vector3.Dot(c.transform.position - p, f) > -5f) return false;   // still ahead of the ship
        }
        return true;
    }

    Vector3 Ahead(float dist, float spread)
    {
        Vector3 p = ship.transform.position;
        Vector3 f = ship.Velocity.sqrMagnitude > 1f ? ship.Velocity.normalized : Vector3.forward;

        return p + f * dist + new Vector3(Random.Range(-spread, spread), Random.Range(-spread, spread) * 0.6f, Random.Range(-spread, spread) * 0.5f);
    }

    void Spawn()
    {
        if (field == null || ship == null || step < 0 || step >= Script.Length) return;
        targets.Clear();
        switch (Script[step].need)
        {
            case Need.Rocks:
                for (int i = 0; i < 6; i++) targets.Add(field.SpawnRock(Ahead(150f + i * 14f, 22f), Random.Range(2.2f, 3.6f)));
                break;
            case Need.Torpedo:
                targets.Add(field.SpawnRock(Ahead(190f, 4f), 7f));
                break;
            case Need.Nitro:
                for (int i = 0; i < 6; i++) targets.Add(field.SpawnPickup(Ahead(110f + i * 9f, 0f), false));
                break;
            case Need.Drones:
            {
                Vector3 c = Ahead(300f, 10f);
                for (int i = 0; i < 2; i++)
                {
                    Vector3 pos = c + new Vector3(i == 0 ? -14f : 14f, 4f, 0f);
                    Vector3 v = (ship.transform.position + Vector3.forward * 60f - pos).normalized * 22f;   // slow, straight at you
                    targets.Add(field.SpawnEnemy(pos, v, false));
                }
                break;
            }
            case Need.Shield:
                targets.Add(field.SpawnPickup(Ahead(130f, 0f), true));
                break;
            case Need.Gate:
                game.MoveGate(Ahead(520f, 0f));
                break;
        }
        targetsAtStart = targets.Count;
    }

    // ------------------------------------------------------------------ face and hologram

    void Animate()
    {
        float dt = Time.deltaTime;
        // the figure builds up from the bottom (and dissolves from the top down when the transmission ends);
        // the light rays come first and go last
        float k = Mathf.SmoothStep(0f, 1f, visible);
        panel.alpha = Mathf.Clamp01(visible * 4f);
        holo.SetFloat("_Reveal", Mathf.Lerp(-0.05f, figureTop + 0.05f, Mathf.Clamp01((k - 0.15f) / 0.85f)));
        rayLevel = Mathf.Clamp01(visible * 3f);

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

        // signal glitches at random moments and random heights: slices of the figure jump sideways and tear,
        // sometimes the whole picture jerks and the beam flickers
        if (Time.time > nextBandGlitch)
        {
            nextBandGlitch = Time.time + Random.Range(1.2f, 4.5f);
            glitchUntil = Time.time + Random.Range(0.06f, 0.28f);
            band = RandomBand();
            band2 = Random.value < 0.45f ? RandomBand() : Vector4.zero;
            if (Random.value < 0.3f) glitch = Mathf.Max(glitch, Random.Range(0.5f, 1f));
        }
        bool on = Time.time < glitchUntil;
        if (on && Random.value < 0.25f) band.x += Random.Range(-0.02f, 0.02f);   // the tear wanders while it lasts
        holo.SetVector("_Band", on ? band : Vector4.zero);
        holo.SetVector("_Band2", on ? band2 : Vector4.zero);
        if (Time.time > nextGlitch) { glitch = Mathf.Max(glitch, Random.Range(0.4f, 1f)); nextGlitch = Time.time + Random.Range(3f, 8f); }
        glitch = Mathf.MoveTowards(glitch, 0f, dt * 3.5f);
        holo.SetFloat("_Glitch", glitch);
        if (holoImage != null)
            holoImage.anchoredPosition = on && band.w > 0f && Random.value < 0.35f ? new Vector2(Random.Range(-6f, 6f), Random.Range(-2f, 2f)) : Vector2.zero;
        UpdateRays(Time.time, on);
        if (beamMat != null)
        {
            float flick = 0.85f + 0.15f * Mathf.PerlinNoise(Time.time * 7f, 0.5f) - (on ? Random.Range(0f, 0.4f) : 0f);
            beamMat.SetColor("_Color", new Color(0.9f, 2.1f, 3.2f, 1f) * flick * rayLevel);
        }
    }
}
