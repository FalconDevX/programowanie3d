using System.IO;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// Scene generator for "X-Wing Runner" (Lab 6 - game menu with scene handling + starfighter game).
// Editor menu: Lab6 > Build Scenes  /  Lab6 > Build Game (Linux)
// Batch: Unity -batchmode -executeMethod ProjectBuilder.BuildAllBatch
public static class ProjectBuilder
{
    const string SceneDir = "Assets/Scenes";
    const string MatDir = "Assets/Materials";
    static readonly string[] Scenes =
    {
        SceneDir + "/Menu.unity",          // 0
        SceneDir + "/Game.unity",          // 1
        SceneDir + "/Instructions.unity",  // 2
        SceneDir + "/GameOver.unity",      // 3
    };

    static Font fontBold, fontRegular, fontLight;
    static Sprite sBrackets, sHandle, sCheckbox, sCheckmark, sCrosshair, sCrosshairSmall, sVignette, sSpark, menuBackground, gradient;
    static Material matGlow, matGlowSoft;
    static ModelBuilder.Set models;
    static Material[] skies;

    // minimalist monochrome palette: grey text, pure white as the only highlight
    static readonly Color TextColor = new Color(0.84f, 0.85f, 0.87f);
    static readonly Color Dim = new Color(0.72f, 0.74f, 0.77f);
    static readonly Color Accent = new Color(1f, 1f, 1f);
    static readonly Color Gold = new Color(1f, 0.8f, 0.12f);
    static Sprite sFrame, sEmblem;
    static readonly Color Danger = new Color(1f, 0.4f, 0.32f);
    static readonly Color PanelColor = new Color(0.012f, 0.014f, 0.02f, 0.97f);

    // ------------------------------------------------------------------ entry points

    [MenuItem("Lab6/Build Scenes")]
    public static void BuildScenes()
    {
        PrepareAssets();
        PlatformPrefabs();                   // platform prefabs from the earlier part of the lab
        models = ModelBuilder.BuildAll();    // game models
        MenuScene();
        GameScene();
        InstructionsScene();
        GameOverScene();

        EditorBuildSettings.scenes = System.Array.ConvertAll(Scenes, s => new EditorBuildSettingsScene(s, true));
        PlayerSettings.productName = "Star Wars: Wings of Republic";
        PlayerSettings.companyName = "WIMIiP";
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 1600;
        PlayerSettings.defaultScreenHeight = 900;
        PlayerSettings.resizableWindow = true;

        RealismSetup.Apply();                // real sky / planet maps, rock detail, camera look
        HdrpMigration.ConvertProject();      // the generators above still write URP materials / lights
        AssetDatabase.SaveAssets();
        EditorSceneManager.OpenScene(Scenes[0]);
        Debug.Log("[Lab6] Scenes built.");
    }

    [MenuItem("Lab6/Build Game (Linux)")]
    public static bool BuildGame()
    {
        var options = new BuildPlayerOptions
        {
            scenes = Scenes,
            locationPathName = "Build/Linux/XWingRunner.x86_64",
            target = BuildTarget.StandaloneLinux64,
            options = BuildOptions.None,
        };
        var report = BuildPipeline.BuildPlayer(options);
        Debug.Log($"[Lab6] Build: {report.summary.result}, errors: {report.summary.totalErrors}, size: {report.summary.totalSize / 1048576f:F1} MB");
        return report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded;
    }

    [MenuItem("Lab6/Build Game (Windows)")]
    public static bool BuildWindows()
    {
        var options = new BuildPlayerOptions
        {
            scenes = Scenes,
            locationPathName = "Build/Windows/WingsOfRepublic.exe",
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None,
        };
        var report = BuildPipeline.BuildPlayer(options);
        Debug.Log($"[Lab6] Windows build: {report.summary.result}, errors: {report.summary.totalErrors}, size: {report.summary.totalSize / 1048576f:F1} MB");
        return report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded;
    }

    public static void BuildAllBatch()
    {
        BuildScenes();
        bool ok = System.Environment.GetEnvironmentVariable("LAB6_SKIP_PLAYER") == "1" || BuildGame();
        EditorSceneManager.OpenScene(Scenes[0]);
        EditorApplication.Exit(ok ? 0 : 1);
    }

    // ------------------------------------------------------------------ assets

    static void PrepareAssets()
    {
        Directory.CreateDirectory(SceneDir);
        Directory.CreateDirectory(MatDir);

        menuBackground = ImportSprite("Assets/Art/UI/MenuBackground.jpg", Vector4.zero, 4096);
        gradient = ImportSprite("Assets/Art/UI/Gradient.png", Vector4.zero);
        sBrackets = ImportSprite("Assets/Art/UI/Brackets.png", new Vector4(24, 24, 24, 24));
        sFrame = ImportSprite("Assets/Art/UI/Frame.png", new Vector4(8, 8, 8, 8));
        sEmblem = ImportSprite("Assets/Art/UI/Emblem.png", Vector4.zero);
        sHandle = ImportSprite("Assets/Art/UI/SliderHandle.png", Vector4.zero);
        sCheckbox = ImportSprite("Assets/Art/UI/Checkbox.png", Vector4.zero);
        sCheckmark = ImportSprite("Assets/Art/UI/Checkmark.png", Vector4.zero);
        sCrosshair = ImportSprite("Assets/Art/UI/Crosshair.png", Vector4.zero);
        sCrosshairSmall = ImportSprite("Assets/Art/UI/CrosshairSmall.png", Vector4.zero);
        sVignette = ImportSprite("Assets/Art/UI/Vignette.png", Vector4.zero);
        sSpark = ImportSprite("Assets/Art/UI/Spark.png", Vector4.zero);
        foreach (var f in new[] { "Button", "Panel", "SliderBg", "SliderFill" })
            ImportSprite($"Assets/Art/UI/{f}.png", Vector4.zero);
        foreach (var file in Directory.GetFiles("Assets/Art/Icons", "*.png"))
            ImportSprite(file.Replace('\\', '/'), Vector4.zero);

        fontBold = AssetDatabase.LoadAssetAtPath<Font>("Assets/Fonts/Rajdhani-Bold.ttf");
        fontRegular = AssetDatabase.LoadAssetAtPath<Font>("Assets/Fonts/Rajdhani-Regular.ttf");
        fontLight = AssetDatabase.LoadAssetAtPath<Font>("Assets/Fonts/Rajdhani-Light.ttf");

        matGlow = Mat("UI_Glow", "Lab6/UIGlow", m => m.SetFloat("_Brightness", 1.05f));
        matGlowSoft = Mat("UI_GlowSoft", "Lab6/UIGlow", m => m.SetFloat("_Brightness", 1.0f));

        // audio: music streamed (Vorbis), short effects decompressed on load
        foreach (var file in Directory.GetFiles("Assets/Audio", "*.wav"))
        {
            var ai = (AudioImporter)AssetImporter.GetAtPath(file.Replace('\\', '/'));
            var s = ai.defaultSampleSettings;
            bool music = file.Contains("Music");
            s.loadType = music ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = 0.7f;
            ai.defaultSampleSettings = s;
            ai.forceToMono = true;
            ai.SaveAndReimport();
        }

        // space skies: three nebula panoramas + shader stars
        skies = new Material[3];
        for (int i = 0; i < 3; i++)
        {
            string path = $"Assets/Art/Space/Nebula{i + 1}.png";
            var ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.textureType = TextureImporterType.Default;
            ti.mipmapEnabled = false;
            ti.wrapModeU = TextureWrapMode.Repeat;
            ti.wrapModeV = TextureWrapMode.Clamp;
            ti.maxTextureSize = 2048;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            ti.SaveAndReimport();
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            skies[i] = Mat($"Sky_Nebula{i + 1}", "Lab6/SpaceSkybox", m =>
            {
                m.SetTexture("_MainTex", tex);
                m.SetColor("_Tint", Color.white);
                m.SetFloat("_Exposure", 1.5f);
                m.SetFloat("_StarDensity", 0.4f);
                m.SetFloat("_StarBrightness", 6f);
            });
        }
    }

    static Sprite ImportSprite(string path, Vector4 border, int maxSize = 2048)
    {
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        if (ti == null) throw new System.Exception("Missing texture " + path);
        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Single;
        ti.spriteBorder = border;
        ti.alphaIsTransparency = true;
        ti.mipmapEnabled = false;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.maxTextureSize = maxSize;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
        ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    static Sprite Icon(string name) => AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/Art/Icons/{name}.png");

    static Material Mat(string name, string shader, System.Action<Material> setup)
    {
        string path = $"{MatDir}/{name}.mat";
        var sh = Shader.Find(shader);
        if (sh == null) throw new System.Exception("Missing shader " + shader);
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(sh);
            AssetDatabase.CreateAsset(m, path);
        }
        m.shader = sh;
        setup?.Invoke(m);
        EditorUtility.SetDirty(m);
        return m;
    }

    // Simple post-processing: Bloom + ACES tonemapping + light vignette
    static VolumeProfile Profile()
    {
        string path = $"{MatDir}/PostProcessing.asset";
        var p = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
        if (p != null) return p;
        p = ScriptableObject.CreateInstance<VolumeProfile>();
        AssetDatabase.CreateAsset(p, path);

        var b = Add<Bloom>(p);
        b.threshold.Override(0.9f);
        b.intensity.Override(1.0f);
        b.scatter.Override(0.7f);
        b.highQualityFiltering.Override(true);
        Add<Tonemapping>(p).mode.Override(TonemappingMode.ACES);
        var ca = Add<ColorAdjustments>(p);
        ca.postExposure.Override(0.2f);
        ca.contrast.Override(8f);
        Add<Vignette>(p).intensity.Override(0.25f);

        EditorUtility.SetDirty(p);
        return p;
    }

    static T Add<T>(VolumeProfile p) where T : VolumeComponent
    {
        var c = p.Add<T>(true);
        c.name = typeof(T).Name;
        AssetDatabase.AddObjectToAsset(c, p);
        return c;
    }

    // ------------------------------------------------------------------ scene objects

    static UnityEngine.SceneManagement.Scene NewScene()
    {
        return EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
    }

    static Camera CreateCamera(CameraClearFlags clear)
    {
        var go = new GameObject("Main Camera");
        go.tag = "MainCamera";
        go.transform.position = new Vector3(0, 1, -10);
        var cam = go.AddComponent<Camera>();
        cam.clearFlags = clear;
        cam.backgroundColor = Color.black;
        cam.allowHDR = true;
        go.AddComponent<AudioListener>();
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        go.AddComponent<CameraQuality>();
        return cam;
    }

    static Light Sun(Vector3 euler, float intensity = 1.5f)
    {
        var go = new GameObject("Directional Light");
        go.transform.rotation = Quaternion.Euler(euler);
        var l = go.AddComponent<Light>();
        l.type = LightType.Directional;
        l.color = new Color(1f, 0.96f, 0.88f);
        l.intensity = intensity;
        l.shadows = LightShadows.Soft;
        RenderSettings.sun = l;
        return l;
    }

    static void SpaceEnvironment(Material sky)
    {
        RenderSettings.skybox = sky;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.12f, 0.14f, 0.22f);
        RenderSettings.ambientEquatorColor = new Color(0.07f, 0.07f, 0.11f);
        RenderSettings.ambientGroundColor = new Color(0.03f, 0.03f, 0.05f);
        RenderSettings.fog = false;
    }

    static void GlobalVolume()
    {
        var go = new GameObject("Global Volume");
        var v = go.AddComponent<Volume>();
        v.isGlobal = true;
        v.sharedProfile = Profile();
    }

    static SceneController Controller() => new GameObject("SceneController").AddComponent<SceneController>();

    static void EventSystemObject()
    {
        var go = new GameObject("EventSystem", typeof(EventSystem));
        go.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
    }

    static void Sounds()
    {
        var d = new GameObject("SoundManager").AddComponent<SoundManager>();
        AudioClip C(string n) => AssetDatabase.LoadAssetAtPath<AudioClip>($"Assets/Audio/{n}.wav");
        d.menuMusic = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/MenuTheme.mp3"); d.laser = C("Laser"); d.torpedo = C("Torpedo"); d.explosion = C("Explosion"); d.asteroidExplosions = new[] { C("AsteroidExplosion1"), C("AsteroidExplosion2"), C("AsteroidExplosion3"), C("AsteroidExplosion4") }; d.hit = C("Hit");
        d.click = C("Click"); d.hover = C("Hover"); d.pickup = C("Pickup"); d.levelComplete = C("LevelComplete");
        d.countdown = C("Countdown"); d.go = C("Go"); d.flyby = C("Flyby");
    }

    // A copy of a prefab as a plain decoration (gameplay scripts and sounds removed)
    static GameObject Decoration(GameObject prefab)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(mb);
        foreach (var a in go.GetComponentsInChildren<AudioSource>(true)) Object.DestroyImmediate(a);
        var cockpit = go.transform.Find("Pivot/Cockpit");
        if (cockpit != null) Object.DestroyImmediate(cockpit.gameObject);
        return go;
    }

    // ------------------------------------------------------------------ UI helpers

    static Canvas CreateCanvas(Camera cam, string name = "Canvas", float distance = 1f)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = 5;
        var c = go.AddComponent<Canvas>();
        c.renderMode = RenderMode.ScreenSpaceCamera;  // UI goes through post-processing (Bloom)
        c.worldCamera = cam;
        c.planeDistance = distance;
        var sc = go.AddComponent<CanvasScaler>();
        sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920, 1080);
        sc.matchWidthOrHeight = 0.5f;
        go.AddComponent<GraphicRaycaster>();
        return c;
    }

    static RectTransform Element(string name, Transform parent, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = 5;
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return rt;
    }

    static RectTransform Anchor(RectTransform rt, Vector2 a)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = a;
        return rt;
    }

    static RectTransform Stretch(RectTransform rt, float pad = 0f)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(-pad, -pad);
        rt.offsetMax = new Vector2(pad, pad);
        return rt;
    }

    static Text Label(Transform parent, string name, string text, int size, Color color, Vector2 pos, Vector2 dim,
                      TextAnchor align = TextAnchor.MiddleLeft, bool bold = false, Material mat = null)
    {
        var rt = Element(name, parent, pos, dim);
        var t = rt.gameObject.AddComponent<Text>();
        t.text = text;
        t.font = bold ? fontRegular : fontLight;   // thin, minimalist type
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.supportRichText = true;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        if (mat != null) t.material = mat;
        var s = rt.gameObject.AddComponent<Shadow>();
        s.effectColor = new Color(0f, 0f, 0f, 0.55f);
        s.effectDistance = new Vector2(1.5f, -1.5f);
        return t;
    }

    static Image Img(Transform parent, string name, Sprite sprite, Vector2 pos, Vector2 dim, Color color, Material mat = null)
    {
        var rt = Element(name, parent, pos, dim);
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = false;
        if (mat != null) img.material = mat;
        if (sprite != null && sprite.border != Vector4.zero) img.type = Image.Type.Sliced;
        return img;
    }

    // Minimalist text button: no frame - on hover the label slides right, turns white and corner brackets appear
    static Button TextButton(Transform parent, string text, Vector2 pos, Vector2 size, int fontSize, UnityAction action,
                             TextAnchor align = TextAnchor.MiddleLeft, Sprite icon = null)
    {
        var b = ButtonBase(parent, text, pos, size, fontSize, align, icon);
        if (action != null) UnityEventTools.AddPersistentListener(b.onClick, action);
        return b;
    }

    static Button TextButton(Transform parent, string text, Vector2 pos, Vector2 size, int fontSize, UnityAction<int> action, int arg)
    {
        var b = ButtonBase(parent, text, pos, size, fontSize, TextAnchor.MiddleLeft, null);
        UnityEventTools.AddIntPersistentListener(b.onClick, action, arg);
        return b;
    }

    // main-menu entry: centred grey label, gold label + gold outline frame on hover / selection
    static Button MenuButton(Transform parent, string text, Vector2 pos, Vector2 size, UnityAction action)
    {
        var b = ButtonBase(parent, text, pos, size, 34, TextAnchor.MiddleCenter, null);
        if (action != null) UnityEventTools.AddPersistentListener(b.onClick, action);
        var fx = b.GetComponent<ButtonEffect>();
        var frame = (Image)fx.brackets;
        frame.sprite = sFrame;
        frame.type = Image.Type.Sliced;
        frame.material = null;
        frame.rectTransform.offsetMin = new Vector2(0f, 0f);
        frame.rectTransform.offsetMax = new Vector2(0f, 0f);
        fx.normalColor = new Color(0.66f, 0.68f, 0.7f);
        fx.hoverColor = Gold;
        fx.slide = 0f;
        var label = (Text)fx.label;
        label.material = null;
        return b;
    }

    static Button ButtonBase(Transform parent, string text, Vector2 pos, Vector2 size, int fontSize, TextAnchor align, Sprite icon)
    {
        var rt = Element("Button " + text, parent, pos, size);
        var hit = rt.gameObject.AddComponent<Image>();
        hit.color = new Color(0f, 0f, 0f, 0f);          // invisible, only catches the pointer
        var b = rt.gameObject.AddComponent<Button>();
        b.targetGraphic = hit;
        b.transition = Selectable.Transition.None;

        var brackets = Img(rt, "Brackets", sBrackets, Vector2.zero, Vector2.zero, new Color(1f, 1f, 1f, 0f), matGlow);
        Stretch(brackets.rectTransform);
        brackets.rectTransform.offsetMin = new Vector2(-18f, -2f);
        brackets.rectTransform.offsetMax = new Vector2(18f, 2f);

        var content = Stretch(Element("Content", rt, Vector2.zero, Vector2.zero));
        float left = 0f;
        Image ic = null;
        if (icon != null)
        {
            float s = fontSize * 0.7f;
            ic = Img(content, "Icon", icon, new Vector2(-size.x / 2f + s / 2f, 0f), new Vector2(s, s), TextColor, matGlow);
            left = s + 16f;
        }
        var label = Label(content, "Text", text, fontSize, TextColor, Vector2.zero, Vector2.zero, align, true, matGlow);
        Stretch(label.rectTransform);
        label.rectTransform.offsetMin = new Vector2(left, 0f);

        var fx = rt.gameObject.AddComponent<ButtonEffect>();
        fx.label = label;
        fx.icon = ic;
        fx.brackets = brackets;
        fx.normalColor = TextColor;
        fx.hoverColor = Accent;
        return b;
    }

    static CanvasGroup Panel(Transform parent, string name, Vector2 pos, Vector2 dim, string header)
    {
        var img = Img(parent, name, null, pos, dim, PanelColor);
        img.raycastTarget = true;   // the panel blocks clicks to whatever is behind it
        var cg = img.gameObject.AddComponent<CanvasGroup>();
        var br = Img(img.transform, "Corners", sBrackets, Vector2.zero, Vector2.zero, new Color(1f, 1f, 1f, 0.3f), matGlowSoft);
        Stretch(br.rectTransform, 4f);
        if (header != null)
        {
            Label(img.transform, "Header", header, 44, TextColor, new Vector2(0f, dim.y / 2f - 64f), new Vector2(dim.x - 120f, 60f),
                  TextAnchor.MiddleLeft, true, matGlowSoft);
            Img(img.transform, "Line", null, new Vector2(0f, dim.y / 2f - 100f), new Vector2(dim.x - 120f, 1.5f),
                new Color(1f, 1f, 1f, 0.18f), matGlowSoft);
        }
        return cg;
    }

    // settings panel (menu and in-game pause menu share it); close = what the CLOSE button does
    static CanvasGroup SettingsUi(Transform parent, UnityAction close)
    {
        var sp = Panel(parent, "Panel Settings", new Vector2(0, -20), new Vector2(1100, 760), "SETTINGS");
        var u = sp.gameObject.AddComponent<SettingsPanel>();
        float ry = 236f, dy = -50f;
        (u.master, u.masterValue) = SliderRow(sp.transform, "Master volume", ry, 0f, 1f); ry += dy;
        (u.music, u.musicValue) = SliderRow(sp.transform, "Music", ry, 0f, 1f); ry += dy;
        (u.sfx, u.sfxValue) = SliderRow(sp.transform, "Sound effects", ry, 0f, 1f); ry += dy;
        (u.sensitivity, u.sensitivityValue) = SliderRow(sp.transform, "Mouse sensitivity", ry, 0.4f, 2.5f); ry += dy;
        Label(sp.transform, "Label Quality", "Graphics quality", 30, TextColor, new Vector2(-250f, ry), new Vector2(420f, 50f));
        TextButton(sp.transform, "<", new Vector2(-15f, ry), new Vector2(60f, 50f), 34, u.QualityPrev, TextAnchor.MiddleCenter);
        u.qualityText = Label(sp.transform, "Quality", "HIGH", 30, TextColor, new Vector2(150f, ry), new Vector2(200f, 50f), TextAnchor.MiddleCenter, true);
        TextButton(sp.transform, ">", new Vector2(315f, ry), new Vector2(60f, 50f), 34, u.QualityNext, TextAnchor.MiddleCenter);
        ry += dy;
        Label(sp.transform, "Label View", "Asteroid view distance", 30, TextColor, new Vector2(-250f, ry), new Vector2(420f, 50f));
        TextButton(sp.transform, "<", new Vector2(-15f, ry), new Vector2(60f, 50f), 34, u.ViewPrev, TextAnchor.MiddleCenter);
        u.viewText = Label(sp.transform, "View", "NORMAL", 30, TextColor, new Vector2(150f, ry), new Vector2(200f, 50f), TextAnchor.MiddleCenter, true);
        TextButton(sp.transform, ">", new Vector2(315f, ry), new Vector2(60f, 50f), 34, u.ViewNext, TextAnchor.MiddleCenter);
        ry += dy;
        u.fullscreen = ToggleRow(sp.transform, "Fullscreen", ry); ry += dy;
        u.cockpit = ToggleRow(sp.transform, "Cockpit view  (V)", ry); ry += dy;
        u.invertY = ToggleRow(sp.transform, "Invert mouse Y", ry); ry += dy;
        u.fps = ToggleRow(sp.transform, "FPS counter", ry); ry += dy;
        u.unlockAll = ToggleRow(sp.transform, "Unlock all levels", ry);
        TextButton(sp.transform, "DEFAULTS", new Vector2(-280, -320), new Vector2(300, 60), 34, u.ResetDefaults, TextAnchor.MiddleCenter);
        TextButton(sp.transform, "CLOSE", new Vector2(280, -320), new Vector2(300, 60), 34, close, TextAnchor.MiddleCenter);

        return sp;
    }

    static (Slider, Text) SliderRow(Transform parent, string caption, float y, float min, float max)
    {
        Label(parent, "Label " + caption, caption, 30, TextColor, new Vector2(-250f, y), new Vector2(420f, 50f));
        var rt = Element("Slider " + caption, parent, new Vector2(150f, y), new Vector2(380f, 30f));
        var s = rt.gameObject.AddComponent<Slider>();
        // simplest possible slider: a thin line, a white fill and a small square handle
        var track = Img(rt, "Track", null, Vector2.zero, new Vector2(0f, 2f), new Color(1f, 1f, 1f, 0.2f));
        track.rectTransform.anchorMin = new Vector2(0f, 0.5f);
        track.rectTransform.anchorMax = new Vector2(1f, 0.5f);
        var area = Stretch(Element("Fill Area", rt, Vector2.zero, Vector2.zero));
        var fill = Img(area, "Fill", null, Vector2.zero, Vector2.zero, new Color(1f, 1f, 1f, 0.85f));
        fill.rectTransform.anchorMin = new Vector2(0f, 0.5f);
        fill.rectTransform.anchorMax = new Vector2(1f, 0.5f);
        fill.rectTransform.sizeDelta = new Vector2(0f, 2f);
        var handleArea = Stretch(Element("Handle Slide Area", rt, Vector2.zero, Vector2.zero));
        handleArea.offsetMin = new Vector2(7f, 0f);
        handleArea.offsetMax = new Vector2(-7f, 0f);
        var handle = Img(handleArea, "Handle", null, Vector2.zero, new Vector2(14f, 14f), Color.white);
        handle.rectTransform.anchorMin = new Vector2(0f, 0.5f);
        handle.rectTransform.anchorMax = new Vector2(0f, 0.5f);
        handle.raycastTarget = true;
        s.fillRect = fill.rectTransform;
        s.handleRect = handle.rectTransform;
        s.targetGraphic = handle;
        s.direction = Slider.Direction.LeftToRight;
        s.minValue = min;
        s.maxValue = max;
        s.transition = Selectable.Transition.ColorTint;
        var cb = s.colors;
        cb.normalColor = new Color(0.85f, 0.85f, 0.85f);
        cb.highlightedColor = Color.white;
        s.colors = cb;
        var value = Label(parent, "Value " + caption, "100%", 30, TextColor, new Vector2(420f, y), new Vector2(120f, 50f), TextAnchor.MiddleRight, true);
        return (s, value);
    }

    static Toggle ToggleRow(Transform parent, string caption, float y)
    {
        Label(parent, "Label " + caption, caption, 30, TextColor, new Vector2(-250f, y), new Vector2(420f, 50f));
        var rt = Element("Toggle " + caption, parent, new Vector2(-28f, y), new Vector2(40f, 40f));
        var t = rt.gameObject.AddComponent<Toggle>();
        // plain square: dark box with a 1px outline, a small white square when on
        var bg = Img(rt, "Box", null, Vector2.zero, new Vector2(24f, 24f), new Color(1f, 1f, 1f, 0.06f));
        bg.raycastTarget = true;
        var outline = bg.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(1f, 1f, 1f, 0.55f);
        outline.effectDistance = new Vector2(1f, -1f);
        var mark = Img(rt, "Checkmark", null, Vector2.zero, new Vector2(12f, 12f), Color.white);
        t.targetGraphic = bg;
        t.graphic = mark;
        t.isOn = false;
        return t;
    }

    // ------------------------------------------------------------------ scene: MENU

    static void MenuScene()
    {
        var s = NewScene();
        var cam = CreateCamera(CameraClearFlags.SolidColor);
        Sun(new Vector3(50f, -30f, 0f));
        SpaceEnvironment(skies[0]);
        GlobalVolume();
        Sounds();

        // background image on its own canvas behind the buttons, slowly drifting
        var bgCanvas = CreateCanvas(cam, "Canvas Background", 50f);
        bgCanvas.sortingOrder = -1;
        Object.DestroyImmediate(bgCanvas.GetComponent<GraphicRaycaster>());
        var bg = Stretch(Element("Background", bgCanvas.transform, Vector2.zero, Vector2.zero));
        var bgImg = bg.gameObject.AddComponent<Image>();
        bgImg.sprite = menuBackground;
        bgImg.raycastTarget = false;
        var fit = bg.gameObject.AddComponent<AspectRatioFitter>();
        fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        fit.aspectRatio = menuBackground.rect.width / menuBackground.rect.height;
        bg.gameObject.AddComponent<BackgroundDrift>();
        // light overall darkening + a dark gradient on the left under the menu buttons
        var shade = Stretch(Element("Shade", bgCanvas.transform, Vector2.zero, Vector2.zero));
        var si = shade.gameObject.AddComponent<Image>();
        si.color = new Color(0f, 0f, 0.01f, 0.18f);
        si.raycastTarget = false;
        var left = Element("Shade Left", bgCanvas.transform, Vector2.zero, Vector2.zero);
        left.anchorMin = new Vector2(0f, 0f);
        left.anchorMax = new Vector2(0.42f, 1f);
        left.sizeDelta = Vector2.zero;
        var li = left.gameObject.AddComponent<Image>();
        li.sprite = gradient;
        li.color = new Color(0f, 0f, 0.02f, 0.7f);
        li.raycastTarget = false;
        var vig = Stretch(Element("Vignette", bgCanvas.transform, Vector2.zero, Vector2.zero));
        var vi = vig.gameObject.AddComponent<Image>();
        vi.sprite = sVignette;
        vi.color = new Color(0f, 0f, 0f, 0.55f);
        vi.raycastTarget = false;

        var c = CreateCanvas(cam);
        var sc = Controller();
        var menu = c.gameObject.AddComponent<MainMenu>();

        // title (top centre): small "STAR WARS" between two gold lines, big "WINGS OF REPUBLIC", lines under it split
        // by the emblem (a Republic-style crest with an X-wing in the middle)
        var title = Anchor(Element("Title Block", c.transform, new Vector2(0, -60), new Vector2(1100, 330)), new Vector2(0.5f, 1f));
        // "STAR WARS" in Star Jedi (Boba Fonts, freeware) - the film logo look
        Label(title, "Title Top", "STAR WARS", 64, Gold, new Vector2(0, 112), new Vector2(560, 90), TextAnchor.MiddleCenter, true).font =
            AssetDatabase.LoadAssetAtPath<Font>("Assets/Fonts/Starjedi.ttf") ?? fontBold;
        Img(title, "Line TL", null, new Vector2(-415, 108), new Vector2(290, 7), Gold);
        Img(title, "Line TR", null, new Vector2(415, 108), new Vector2(290, 7), Gold);
        Label(title, "Title", "WINGS OF REPUBLIC", 128, Gold, new Vector2(0, 8), new Vector2(1100, 170), TextAnchor.MiddleCenter, true).font = fontBold;
        Img(title, "Line BL", null, new Vector2(-310, -122), new Vector2(420, 7), Gold);
        Img(title, "Line BR", null, new Vector2(310, -122), new Vector2(420, 7), Gold);
        Img(title, "Emblem", sEmblem, new Vector2(0, -130), new Vector2(160, 160), Gold);

        // menu items - centred column, the selected / hovered one in a gold frame
        // menu column on the left, over the dark side of the picture
        var col = Anchor(Element("Menu Items", c.transform, new Vector2(330, -150), new Vector2(460, 420)), new Vector2(0f, 0.5f));
        Vector2 size = new Vector2(440, 64);
        float y0 = 170f, step = 64f;
        var play = MenuButton(col, "PLAY", new Vector2(0, y0), size, sc.StartGame);
        menu.playLabel = play.transform.Find("Content/Text").GetComponent<Text>();
        MenuButton(col, "TRAINING", new Vector2(0, y0 - step), size, sc.StartTraining);
        var lv = MenuButton(col, "LEVELS", new Vector2(0, y0 - 2 * step), size, null);
        UnityEventTools.AddIntPersistentListener(lv.onClick, menu.TogglePanel, 0);
        var st = MenuButton(col, "SETTINGS", new Vector2(0, y0 - 3 * step), size, null);
        UnityEventTools.AddIntPersistentListener(st.onClick, menu.TogglePanel, 1);
        MenuButton(col, "INSTRUCTIONS", new Vector2(0, y0 - 4 * step), size, sc.GoToInstructions);
        MenuButton(col, "QUIT", new Vector2(0, y0 - 5 * step), size, sc.Quit);

        Label(Anchor(Element("Version", c.transform, new Vector2(-60, 40), new Vector2(400, 40)), new Vector2(1f, 0f)),
              "Text", "v2.0", 22, Dim, new Vector2(200, 20), new Vector2(400, 40), TextAnchor.MiddleRight);

        // ---- level select panel
        var lp = Panel(c.transform, "Panel Levels", new Vector2(0, -20), new Vector2(1100, 760), "SELECT LEVEL");
        int count = Levels.All.Length;
        var cards = new Button[count];
        var locks = new GameObject[count];
        var bests = new Text[count];
        for (int i = 0; i < count; i++)
        {
            var def = Levels.All[i];
            bool enemies = def.enemyInterval > 0f;
            float cardStep = count > 5 ? 88f : 104f;
            float y = 205 - i * cardStep;
            var card = TextButton(lp.transform, "", new Vector2(0, y), new Vector2(940, cardStep - 14f), 36, sc.PlayLevel, i);
            card.name = "Level Card " + (i + 1);
            var content = card.transform.Find("Content");
            var label = content.Find("Text").GetComponent<Text>();
            label.text = $"<size=26><color=#8C9096>{i + 1:00}</color></size>   {def.name}";
            label.rectTransform.offsetMin = new Vector2(24f, 0f);
            // columns (card spans x -470..470): name | description | enemy icon | best score / lock
            var desc = Label(content, "Description", def.description, 22, Dim, new Vector2(70, 0), new Vector2(280, 60));
            desc.horizontalOverflow = HorizontalWrapMode.Wrap;
            desc.lineSpacing = 0.9f;
            if (enemies) Img(content, "Enemy Icon", Icon("Enemy"), new Vector2(245, 0), new Vector2(28, 28), Dim);
            bests[i] = Label(content, "Best", "BEST 0", 24, Accent, new Vector2(365, 0), new Vector2(190, 40), TextAnchor.MiddleRight, true);
            var lockImg = Img(card.transform, "Lock", Icon("Lock"), new Vector2(335, 0), new Vector2(22, 22), Dim);
            locks[i] = lockImg.gameObject;
            card.GetComponent<ButtonEffect>().disabledColor = new Color(0.55f, 0.53f, 0.5f, 0.45f);
            cards[i] = card;
        }
        Label(lp.transform, "Hint", "Complete a level to unlock the next one.  Levels 3–6: enemy fighters!", 24, Dim,
              new Vector2(0, -330), new Vector2(940, 40), TextAnchor.MiddleCenter);
        menu.levelCards = cards;
        menu.locks = locks;
        menu.bestScores = bests;

        // ---- settings panel
        var sp = SettingsUi(c.transform, menu.Close);

        menu.panels = new[] { lp, sp };

        EventSystemObject();
        Object.FindAnyObjectByType<EventSystem>().firstSelectedGameObject = play.gameObject;
        EditorSceneManager.SaveScene(s, Scenes[0]);
    }

    // ------------------------------------------------------------------ scene: GAME

    static void GameScene()
    {
        var s = NewScene();
        var cam = CreateCamera(CameraClearFlags.Skybox);
        cam.fieldOfView = 62f;
        cam.farClipPlane = 5000f;
        var chase = cam.gameObject.AddComponent<ChaseCamera>();
        var sun = Sun(new Vector3(32f, 35f, 0f), 1.8f);
        SpaceEnvironment(skies[0]);
        GlobalVolume();
        Sounds();

        var fx = new GameObject("Effects").AddComponent<Effects>();
        fx.particleMaterial = models.sparkMaterial;
        fx.debrisMaterial = models.debrisMaterial;
        fx.debrisMesh = models.debrisMesh;

        var shipGo = (GameObject)PrefabUtility.InstantiatePrefab(models.player);
        shipGo.transform.position = Vector3.zero;
        var ship = shipGo.GetComponent<PlayerShip>();

        var field = new GameObject("FieldSpawner").AddComponent<FieldSpawner>();
        field.asteroidPrefabs = models.asteroids;
        field.enemyPrefab = models.enemy;
        field.shieldPrefab = models.shield;
        field.crystalPrefab = models.crystal;


        var gm = new GameObject("GameManager").AddComponent<GameManager>();
        gm.player = ship;
        gm.field = field;
        gm.chaseCamera = chase;
        gm.sun = sun;
        gm.skies = skies;
        gm.finishGatePrefab = models.gate;
        gm.planetPrefabs = models.planets;
        chase.target = ship;
        chase.transform.position = new Vector3(0f, 2.1f, -9f);
        chase.transform.LookAt(new Vector3(0f, 0.6f, 28f));

        // ---- HUD
        var c = CreateCanvas(cam, "HUD", 0.31f);
        gm.canvasRect = (RectTransform)c.transform;
        var hud = Stretch(Element("HUD Elements", c.transform, Vector2.zero, Vector2.zero));
        hud.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;

        var vig = Img(hud, "Vignette", sVignette, Vector2.zero, Vector2.zero, new Color(1f, 0.1f, 0.05f, 0f));
        Stretch(vig.rectTransform);
        gm.vignette = vig;

        // top left: level, shields, torpedoes
        var tl = Anchor(Element("Top Left", hud, new Vector2(50, -36), new Vector2(620, 160)), new Vector2(0f, 1f));
        gm.levelText = Label(tl, "Level", "LEVEL 1/5", 28, TextColor, new Vector2(310, 60), new Vector2(620, 40), bold: true, mat: matGlowSoft);
        Img(tl, "Line", null, new Vector2(60, 36), new Vector2(120, 1.5f), Accent, matGlowSoft);
        Label(tl, "Shields Caption", "SHIELDS", 20, Dim, new Vector2(310, 12), new Vector2(620, 28), bold: true);
        gm.shieldIcons = new Image[PlayerShip.MaxShields];
        for (int i = 0; i < gm.shieldIcons.Length; i++)
            gm.shieldIcons[i] = Img(tl, "Shield " + (i + 1), Icon("Shield"), new Vector2(16 + i * 40, -20), new Vector2(32, 32), TextColor, matGlowSoft);
        Label(tl, "Torpedo Caption", "TORPEDOES  ·  RMB", 20, Dim, new Vector2(310, -52), new Vector2(620, 28), bold: true);
        gm.torpedoIcons = new Image[PlayerShip.MaxTorpedoes];
        for (int i = 0; i < gm.torpedoIcons.Length; i++)
            gm.torpedoIcons[i] = Img(tl, "Torpedo " + (i + 1), Icon("Torpedo"), new Vector2(14 + i * 34, -82), new Vector2(28, 28), Accent, matGlowSoft);

        // top centre: route progress
        var tc = Anchor(Element("Progress", hud, new Vector2(0, -40), new Vector2(600, 60)), new Vector2(0.5f, 1f));
        var track = Img(tc, "Track", null, new Vector2(0, 14), new Vector2(600, 2), new Color(1f, 1f, 1f, 0.22f));
        var fill = Img(track.transform, "Fill", null, Vector2.zero, Vector2.zero, Accent, matGlowSoft);
        Stretch(fill.rectTransform);
        fill.rectTransform.offsetMin = new Vector2(0f, -1f);
        fill.rectTransform.offsetMax = new Vector2(0f, 1f);
        fill.rectTransform.anchorMax = new Vector2(0f, 1f);
        gm.progressFill = fill.rectTransform;
        Img(tc, "Finish", Icon("Star"), new Vector2(316, 14), new Vector2(20, 20), Accent, matGlowSoft);
        gm.distanceText = Label(tc, "Distance", "0 / 0 m", 22, Dim, new Vector2(0, -14), new Vector2(600, 30), TextAnchor.MiddleCenter, true);

        // top right: score
        var tr = Anchor(Element("Top Right", hud, new Vector2(-50, -36), new Vector2(420, 140)), new Vector2(1f, 1f));
        Label(tr, "Score Caption", "SCORE", 20, Dim, new Vector2(210, 56), new Vector2(420, 28), TextAnchor.MiddleRight, true);
        gm.scoreText = Label(tr, "Score", "0", 52, TextColor, new Vector2(420, 14), new Vector2(420, 60), TextAnchor.MiddleRight, true, matGlowSoft);
        gm.scoreText.rectTransform.pivot = new Vector2(1f, 0.5f);
        gm.fpsText = Label(tr, "FPS", "60 FPS", 20, new Color(0.6f, 1f, 0.6f), new Vector2(210, -30), new Vector2(420, 28), TextAnchor.MiddleRight, true);

        // controls hint at the bottom
        Label(Anchor(Element("Bottom", hud, new Vector2(0, 24), new Vector2(1200, 36)), new Vector2(0.5f, 0f)),
              "Hint", "MOUSE  steer   ·   LMB / SPACE  lasers   ·   RMB / F  torpedo   ·   W / S  throttle   ·   SHIFT  nitro   ·   A / D  roll   ·   Q  missile   ·   V  view   ·   ESC  pause", 20,
              new Color(TextColor.r, TextColor.g, TextColor.b, 0.45f), new Vector2(600, 18), new Vector2(1200, 36), TextAnchor.MiddleCenter, true);

        // crosshairs (placed every frame along the line of fire) + steering marker
        var line = Img(hud, "Aim Line", null, Vector2.zero, new Vector2(10, 1.5f), new Color(1f, 1f, 1f, 0.5f));
        gm.aimLine = line.rectTransform;
        gm.aimMarker = Img(hud, "Nose Dot", sSpark, Vector2.zero, new Vector2(16, 16), Color.white, matGlowSoft).rectTransform;
        gm.crosshairFar = Img(hud, "Crosshair Far", sCrosshair, Vector2.zero, new Vector2(100, 100), TextColor, matGlowSoft).rectTransform;
        gm.crosshairNear = Img(hud, "Crosshair Near", sCrosshairSmall, Vector2.zero, new Vector2(52, 52), TextColor, matGlowSoft).rectTransform;

        // centre messages
        gm.countdownText = Label(hud, "Countdown", "3", 140, TextColor, new Vector2(0, 120), new Vector2(800, 200), TextAnchor.MiddleCenter, true, matGlow);
        gm.messageText = Label(hud, "Message", "", 48, TextColor, new Vector2(0, -150), new Vector2(1400, 160), TextAnchor.MiddleCenter, true, matGlowSoft);

        var flash = Img(c.transform, "Hyperspace Flash", null, Vector2.zero, Vector2.zero, new Color(1f, 1f, 1f, 0f));
        Stretch(flash.rectTransform);
        gm.flash = flash;

        // ---- pause panel
        var pp = Panel(c.transform, "Panel Pause", Vector2.zero, new Vector2(560, 520), "PAUSED");
        TextButton(pp.transform, "RESUME", new Vector2(0, 110), new Vector2(440, 64), 44, gm.Resume);
        TextButton(pp.transform, "RESTART", new Vector2(0, 40), new Vector2(440, 64), 44, gm.Restart);
        TextButton(pp.transform, "SETTINGS", new Vector2(0, -30), new Vector2(440, 64), 44, gm.OpenSettings);
        TextButton(pp.transform, "MAIN MENU", new Vector2(0, -100), new Vector2(440, 64), 44, gm.MainMenu);
        Label(pp.transform, "Hint", "ESC  resume   ·   V  cockpit view", 22, Dim, new Vector2(0, -190), new Vector2(480, 36), TextAnchor.MiddleCenter);
        gm.pausePanel = pp;
        gm.settingsPanel = SettingsUi(c.transform, gm.CloseSettings);

        // ---- level complete panel
        var cp = Panel(c.transform, "Panel Complete", Vector2.zero, new Vector2(900, 560), "LEVEL COMPLETE");
        gm.completeTitle = cp.transform.Find("Header").GetComponent<Text>();
        gm.completeTitle.color = Accent;
        gm.completeStats = Label(cp.transform, "Stats", "", 32, TextColor, new Vector2(0, 30), new Vector2(780, 240));
        gm.completeStats.lineSpacing = 1.15f;
        var next = TextButton(cp.transform, "NEXT LEVEL", new Vector2(200, -200), new Vector2(340, 64), 40, gm.Next, TextAnchor.MiddleCenter);
        gm.nextButtonText = next.transform.Find("Content/Text").GetComponent<Text>();
        TextButton(cp.transform, "MENU", new Vector2(-200, -200), new Vector2(340, 64), 40, gm.MainMenu, TextAnchor.MiddleCenter);
        gm.completePanel = cp;

        EventSystemObject();
        EditorSceneManager.SaveScene(s, Scenes[1]);
    }

    // ------------------------------------------------------------------ scene: INSTRUCTIONS

    static void InstructionsScene()
    {
        var s = NewScene();
        var cam = CreateCamera(CameraClearFlags.Skybox);
        cam.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        cam.fieldOfView = 50f;
        cam.farClipPlane = 5000f;
        var city = (GameObject)PrefabUtility.InstantiatePrefab(models.planets[5]);
        city.transform.position = new Vector3(1150f, 520f, 2300f);
        Sun(new Vector3(25f, -40f, 0f), 1.6f);
        SpaceEnvironment(skies[1]);
        GlobalVolume();
        Sounds();

        // models next to the instructions
        var ship = Decoration(models.player);
        ship.transform.SetPositionAndRotation(new Vector3(3.4f, 0.6f, 9f), Quaternion.Euler(15f, -140f, 10f));
        ship.transform.localScale = Vector3.one * 1.3f;
        ship.AddComponent<Spinner>().speed = new Vector3(0f, 18f, 0f);
        var enemy = Decoration(models.enemy);
        enemy.transform.SetPositionAndRotation(new Vector3(5f, -2.3f, 14f), Quaternion.Euler(10f, 200f, 0f));
        enemy.AddComponent<Spinner>().speed = new Vector3(0f, -12f, 0f);
        var rock = Decoration(models.asteroids[2]);
        rock.transform.SetPositionAndRotation(new Vector3(7.5f, 3.2f, 16f), Random.rotation);
        rock.transform.localScale = Vector3.one * 2.2f;
        rock.AddComponent<Spinner>().speed = new Vector3(6f, 10f, 3f);

        var c = CreateCanvas(cam);
        var sc = Controller();
        var p = Panel(c.transform, "Panel Instructions", new Vector2(-400, 0), new Vector2(1020, 900), "HOW TO PLAY");
        string[,] rows =
        {
            { "Mouse", "<b>Mouse</b> - push the dot to turn. <b>W/S</b> throttle, <b>Shift</b> boost, <b>A/D</b> roll. Slow down to turn tighter." },
            { "Crosshair", "<b>LMB / Space</b> - lasers. Aim at the red lead circle. Lasers overheat - fire in bursts." },
            { "Torpedo", "<b>Q</b> - homing missile: keep an enemy in the reticle to lock on. <b>RMB/F</b> - torpedo (big blast)." },
            { "Asteroid", "<b>Asteroids</b> don't move - dodge them or blast them (big ones take several hits)." },
            { "Enemy", "<b>Enemy fighters</b> (from level 3) fly at their own speed - they close in much faster than rocks." },
            { "Shield", "<b>Shields</b> - you have 3, every crash costs one. Green crystals with a ring give +1 shield and +1 torpedo." },
            { "Star", "<b>Blue crystals</b> fill the <b>nitro</b> bar - hold SHIFT to burn it. No turning back: race to <b>gate B</b> (orange marker) - beat your best time." },
        };
        for (int i = 0; i < rows.GetLength(0); i++)
        {
            float y = 255 - i * 88;
            Sprite ic = rows[i, 0] == "Crosshair" ? sCrosshair : Icon(rows[i, 0]);
            Img(p.transform, "Icon " + i, ic, new Vector2(-430, y), new Vector2(44, 44), TextColor, matGlowSoft);
            var t = Label(p.transform, "Row " + i, rows[i, 1], 27, TextColor, new Vector2(40, y), new Vector2(820, 80));
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.lineSpacing = 0.95f;
        }
        Label(p.transform, "Keys", "V  cockpit / chase view     ·     ESC  pause", 26, Dim, new Vector2(0, -350), new Vector2(900, 40), TextAnchor.MiddleCenter, true);
        TextButton(p.transform, "BACK TO MENU", new Vector2(0, -405), new Vector2(420, 60), 38, sc.GoToMenu, TextAnchor.MiddleCenter);
        EventSystemObject();
        EditorSceneManager.SaveScene(s, Scenes[2]);
    }

    // ------------------------------------------------------------------ scene: GAME OVER

    static void GameOverScene()
    {
        var s = NewScene();
        var cam = CreateCamera(CameraClearFlags.Skybox);
        cam.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        cam.fieldOfView = 50f;
        cam.farClipPlane = 5000f;
        var lava = (GameObject)PrefabUtility.InstantiatePrefab(models.planets[4]);
        lava.transform.position = new Vector3(1000f, -650f, 2100f);
        Sun(new Vector3(20f, -50f, 0f), 1.6f);
        SpaceEnvironment(skies[2]);
        GlobalVolume();
        Sounds();

        var ship = Decoration(models.player);
        ship.transform.SetPositionAndRotation(new Vector3(3.6f, -0.6f, 10f), Quaternion.Euler(-10f, 210f, -15f));
        ship.transform.localScale = Vector3.one * 1.5f;
        ship.AddComponent<Spinner>().speed = new Vector3(0f, 14f, 0f);

        var c = CreateCanvas(cam);
        var sc = Controller();
        var end = c.gameObject.AddComponent<EndScreen>();
        var p = Panel(c.transform, "Panel Game Over", new Vector2(-430, 0), new Vector2(900, 660), null);
        end.title = Label(p.transform, "Title", "GAME OVER", 96, Danger, new Vector2(0, 220), new Vector2(780, 120), TextAnchor.MiddleLeft, true, matGlowSoft);
        end.subtitle = Label(p.transform, "Subtitle", "", 30, Dim, new Vector2(0, 140), new Vector2(780, 44));
        Img(p.transform, "Line", null, new Vector2(0, 104), new Vector2(780, 1.5f), new Color(Accent.r, Accent.g, Accent.b, 0.5f), matGlowSoft);
        end.stats = Label(p.transform, "Stats", "", 38, TextColor, new Vector2(0, -10), new Vector2(780, 200));
        end.stats.lineSpacing = 1.2f;
        var r = TextButton(p.transform, "TRY AGAIN", new Vector2(-195, -230), new Vector2(360, 64), 40, sc.Restart, TextAnchor.MiddleCenter);
        end.restartLabel = r.transform.Find("Content/Text").GetComponent<Text>();
        TextButton(p.transform, "MENU", new Vector2(195, -230), new Vector2(360, 64), 40, sc.GoToMenu, TextAnchor.MiddleCenter);
        EventSystemObject();
        EditorSceneManager.SaveScene(s, Scenes[3]);
    }

    // ------------------------------------------------------------------ platform prefabs (lab slide "Final result 3")

    static Material PlatformMat(string name, Color color, float smoothness = 0.4f)
    {
        return Mat(name, "Universal Render Pipeline/Lit", m =>
        {
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", 0f);
        });
    }

    static GameObject Block(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat, float rotY = 0f)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);
        go.transform.localScale = scale;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    // Obstacle = empty "ObstacleN" object with a shape inside (as in the tutorial video)
    static GameObject Obstacle(Transform tile, int nr, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat, float rotY = 0f)
    {
        var o = new GameObject("Obstacle" + nr);
        o.transform.SetParent(tile, false);
        Block(type, type == PrimitiveType.Sphere ? "Sphere" : "Cube", o.transform, pos, scale, mat, rotY);
        return o;
    }

    static GameObject Tile(string name, float width, float length, System.Func<Transform, GameObject[]> obstacles)
    {
        var root = new GameObject(name);
        Block(PrimitiveType.Cube, "Cube", root.transform, new Vector3(0f, -0.25f, 0f), new Vector3(width, 0.5f, length),
              PlatformMat("Platform", new Color(0.78f, 0.83f, 0.93f), 0.55f));
        var list = obstacles(root.transform);
        var start = new GameObject("StartPoint").transform;
        start.SetParent(root.transform, false);
        start.localPosition = new Vector3(0f, 0f, -length / 2f);
        var end = new GameObject("EndPoint").transform;
        end.SetParent(root.transform, false);
        end.localPosition = new Vector3(0f, 0f, length / 2f);

        var t = root.AddComponent<PlatformTile>();
        t.startPoint = start;
        t.endPoint = end;
        t.obstacles = list;

        var prefab = PrefabUtility.SaveAsPrefabAsset(root, $"Assets/Prefabs/{name}.prefab");
        Object.DestroyImmediate(root);
        return prefab;
    }

    const float PlatformWidth = 12f;

    static GameObject[] PlatformPrefabs()
    {
        Directory.CreateDirectory("Assets/Prefabs");
        var red = PlatformMat("PlatformRed", new Color(0.55f, 0.12f, 0.14f));
        var green = PlatformMat("PlatformGreen", new Color(0.16f, 0.55f, 0.22f));
        var blue = PlatformMat("PlatformBlue", new Color(0.13f, 0.17f, 0.6f));
        var yellow = PlatformMat("PlatformYellow", new Color(0.75f, 0.6f, 0.15f));

        var t1 = Tile("PlatformTile1", PlatformWidth, 30f, t => new[]
        {
            Obstacle(t, 1, PrimitiveType.Cube, new Vector3(-1.8f, 1.25f, -8f), new Vector3(2f, 2.5f, 2f), red),
            Obstacle(t, 2, PrimitiveType.Cube, new Vector3(0.8f, 4f, 3f), new Vector3(0.7f, 8f, 0.7f), blue),
            Obstacle(t, 3, PrimitiveType.Cube, new Vector3(2.2f, 0.6f, 10f), new Vector3(2.8f, 1.2f, 0.5f), green, -15f),
            Obstacle(t, 4, PrimitiveType.Sphere, new Vector3(3.5f, 1.2f, -2f), new Vector3(2.4f, 2.4f, 2.4f), yellow),
            Obstacle(t, 5, PrimitiveType.Cube, new Vector3(-3.5f, 0.75f, 6f), new Vector3(2.5f, 1.5f, 1.5f), blue, 25f),
            Obstacle(t, 6, PrimitiveType.Cube, new Vector3(-3f, 2.5f, -13f), new Vector3(0.6f, 5f, 0.6f), green),
        });

        var t2 = Tile("PlatformTile2", PlatformWidth, 30f, t => new[]
        {
            Obstacle(t, 1, PrimitiveType.Cube, new Vector3(-3.5f, 3f, -2f), new Vector3(0.8f, 6f, 3.2f), red, -20f),
            Obstacle(t, 2, PrimitiveType.Cube, new Vector3(1.5f, 1.75f, 4f), new Vector3(1.6f, 3.5f, 1.6f), blue),
            Obstacle(t, 3, PrimitiveType.Cube, new Vector3(3.5f, 1f, 9f), new Vector3(3.6f, 2f, 0.6f), green, -20f),
            Obstacle(t, 4, PrimitiveType.Cube, new Vector3(4f, 3.5f, -6f), new Vector3(0.7f, 7f, 0.7f), blue),
            Obstacle(t, 5, PrimitiveType.Cube, new Vector3(-2.5f, 1f, 12f), new Vector3(2f, 2f, 2f), red, 45f),
            Obstacle(t, 6, PrimitiveType.Sphere, new Vector3(-1.5f, 2f, -9f), new Vector3(4f, 4f, 4f), yellow),
        });
        return new[] { t1, t2 };
    }
}
