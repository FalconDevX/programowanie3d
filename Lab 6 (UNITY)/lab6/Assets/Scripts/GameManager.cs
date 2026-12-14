using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Level flow: countdown, flight, hits, pickups, pause, completion / destruction, HUD and crosshair.
public class GameManager : MonoBehaviour
{
    public enum GameStateKind { Countdown, Playing, Paused, Completed, Destroyed }
    public GameStateKind State { get; private set; } = GameStateKind.Countdown;

    [Header("World")]
    public PlayerShip player;
    public FieldSpawner field;
    public ChaseCamera chaseCamera;
    public Light sun;
    public Material[] skies;
    public GameObject finishGatePrefab;
    public GameObject[] planetPrefabs;     // background planets, one per level (see LevelDefinition.planet)
    Transform planet;
    Vector3 planetOffset;
    const float PlanetDistance = 2.5f;

    [Header("HUD")]
    public RectTransform canvasRect;
    public Text levelText, scoreText, distanceText, fpsText, countdownText, messageText;
    public RectTransform progressFill;
    public Image[] shieldIcons;
    public Image[] torpedoIcons;
    public RectTransform crosshairFar, crosshairNear, aimMarker;   // aimMarker = white dot where the nose points
    public RectTransform aimLine;                                    // thin line from the nose dot to the crosshair
    public Image vignette;
    public Image flash;                                              // white flash of the hyperspace jump

    [Header("Panels")]
    public CanvasGroup pausePanel;
    public CanvasGroup settingsPanel;   // opened from the pause menu
    public CanvasGroup completePanel;
    public Text completeTitle, completeStats, nextButtonText;

    static readonly Color Accent = new Color(1f, 1f, 1f);
    static readonly Color Pale = new Color(0.92f, 0.89f, 0.82f);
    static readonly Color Danger = new Color(1f, 0.32f, 0.25f);

    LevelDefinition level;
    int bonusPoints;
    int shownScore;
    float scorePunch = 1f;
    float vignetteAlpha;
    Camera cam;
    GameStateKind stateBeforePause;
    float avgDt = 0.016f;
    bool targetInLine;
    bool boundaryMsg;
    bool hudHidden;      // after the hyperspace jump only the background and the level-complete panel stay

    // race from A (start, origin) to B (finish gate)
    Vector3 gatePos;
    Transform gate;
    TunnelWall tunnelWall;
    float raceTime, startDist;
    const float GateRadius = 12f;
    const float GatePass = 10.5f;        // the level ends only when you fly through the ring (its inner radius)
    float lastShipZ = float.NegativeInfinity;
    RectTransform bMarker, bArrow;
    Text bLabel;
    RectTransform leadMarker, lockMarker, heatFill;
    // minimalist reticle (4 short ticks + dot) and the red X kill marker
    readonly Image[] reticleTicks = new Image[5];
    readonly RectTransform[] killTicks = new RectTransform[4];
    RectTransform killMarker;
    float killTime = -10f;
    readonly System.Collections.Generic.List<RectTransform> threatArrows = new System.Collections.Generic.List<RectTransform>();
    Image heatFillImg, heatBg;
    const float StickRadius = 120f;   // canvas units: how far the stick dot can move from the reticle

    public int Score => bonusPoints;

    void Start()
    {
        Time.timeScale = 1f;
        GameState.level = Mathf.Clamp(GameState.level, 0, Levels.All.Length - 1);
        level = GameState.tutorial ? Levels.Training : Levels.All[GameState.level];
        GameState.kills = 0;
        GameState.victory = false;
        cam = chaseCamera.GetComponent<Camera>();
        // The HUD is drawn straight onto the screen (overlay). As a camera-space canvas a few cm in front of a camera
        // kilometres away from the origin it ran out of float precision - wobbly, "bent" text and a shifted layout.
        var hudCanvas = canvasRect.GetComponent<Canvas>();
        hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        hudCanvas.pixelPerfect = false;

        // level environment
        var sky = skies[Mathf.Clamp(level.sky, 0, skies.Length - 1)];
        RenderSettings.skybox = sky;
        sky.SetFloat("_Rotation", level.skyRotation);
        sun.color = level.sunColor;
        DynamicGI.UpdateEnvironment();

        // background planet of this level
        if (planetPrefabs != null && planetPrefabs.Length > 0)
        {
            planet = Instantiate(planetPrefabs[Mathf.Clamp(level.planet, 0, planetPrefabs.Length - 1)]).transform;
            planetOffset = level.planetOffset;
            planet.localScale *= level.planetScale;
            if (!level.shattered)
            {
                // far behind the field and much bigger: ~1.6x the old size on screen, its near side ~2 km away
                // (well past the rocks), with room for the Imperial fleet beside / behind it
                planetOffset *= PlanetDistance;
                planet.localScale *= PlanetDistance * 1.6f;
                cam.farClipPlane = 14000f;
            }
            planet.position = chaseCamera.transform.position + planetOffset;
            if (level.shattered)
                ShatteredPlanet.Create(planet, field.asteroidPrefabs, Effects.I != null ? Effects.I.particleMaterial : null,
                                       chaseCamera.transform, level.sunDir.sqrMagnitude > 0f ? level.sunDir : new Vector3(0.42f, 0.36f, 1f));
        }

        player.speed = level.speed;
        player.baseSpeed = level.speed;
        gatePos = new Vector3(0f, 0f, level.length);
        startDist = level.length;
        GameState.time = 0f;
        player.field = field;
        player.shields = PlayerShip.MaxShields;
        player.torpedoes = PlayerShip.MaxTorpedoes;
        player.missiles = PlayerShip.MaxMissiles;
        chaseCamera.target = player;
        field.Init(level, player, this, chaseCamera.transform, gatePos);
        if (Effects.I != null) Effects.SpaceDust(chaseCamera.transform, Effects.I.particleMaterial);
        // teal haze, back-lit field, light shafts, sun glare (amount depends on the quality setting)
        Atmosphere.Create(level, sun, chaseCamera.transform, player, Effects.I != null ? Effects.I.particleMaterial : null);
        if (level.destroyers) CapitalShips.Create(cam.transform, planet != null ? planetOffset : new Vector3(700f, -260f, 1500f) * PlanetDistance,
                                                  planet != null ? planet.lossyScale.x : 1f, Effects.I != null ? Effects.I.particleMaterial : null);
        // level 1 is the training run: the flight officer's hologram explains the controls
        if (GameState.tutorial) Tutorial.Create(this, player, field, canvasRect, distanceText.font);

        // finish gate - fixed in the middle of the asteroid field at the end of the route
        gate = Instantiate(finishGatePrefab, gatePos, Quaternion.identity).transform;
        CreateGateMarker();
        CreateLeadMarker();
        CreateNitroBar();
        // (no tunnel wall any more - free flight)

        levelText.text = GameState.tutorial ? "TRAINING  ·  FLIGHT SCHOOL" : $"LEVEL {GameState.level + 1}/{Levels.All.Length}  ·  {level.name}";
        ShowPanel(pausePanel, false);
        ShowPanel(settingsPanel, false);
        ShowPanel(completePanel, false);
        countdownText.text = "";
        messageText.text = "";
        if (vignette) vignette.color = new Color(1f, 0.1f, 0.05f, 0f);
        Settings.Changed += OnSettingsChanged;
        OnSettingsChanged();
        LockCursor(true);
        StartCoroutine(Countdown());
    }

    void OnDestroy()
    {
        Settings.Changed -= OnSettingsChanged;
        SoundManager.Muffle(false);   // menus are never muffled
        Time.timeScale = 1f;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
    }

    void OnSettingsChanged()
    {
        if (fpsText) fpsText.gameObject.SetActive(Settings.ShowFps);
        chaseCamera.SetView(Settings.CockpitView);
    }

    // the cursor stays locked to the window during flight - re-lock it when the window regains focus
    void OnApplicationFocus(bool focus)
    {
        if (focus && (State == GameStateKind.Playing || State == GameStateKind.Countdown)) LockCursor(true);
    }

    IEnumerator Countdown()
    {
        // loading screen: compile shaders and upload every mesh / effect before the countdown starts
        yield return ShaderWarmup.Run(cam, field, player, distanceText.font);
        player.controlsEnabled = true;
        messageText.text = GameState.tutorial ? "FLIGHT SCHOOL\n<size=30>Listen to Lt. Voss in the bottom-right corner</size>" : level.name + "\n<size=30>Reach gate B as fast as you can  ·  W throttle  ·  S brake  ·  SHIFT afterburner  ·  Q missile</size>";
        for (int i = 3; i > 0; i--)
        {
            countdownText.text = i.ToString();
            if (SoundManager.I) SoundManager.Play(SoundManager.I.countdown, 0.8f);
            yield return new WaitForSeconds(0.8f);
        }
        countdownText.text = "GO!";
        if (SoundManager.I) SoundManager.Play(SoundManager.I.go, 0.8f);
        State = GameStateKind.Playing;
        yield return new WaitForSeconds(0.9f);
        countdownText.text = "";
        messageText.text = level.enemyInterval > 0f ? "WARNING: ENEMY FIGHTERS IN THE SECTOR" : "";
        yield return new WaitForSeconds(2.5f);
        if (State == GameStateKind.Playing) messageText.text = "";
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.escapeKey.wasPressedThisFrame)
            {
                if (settingsPanel != null && settingsPanel.gameObject.activeSelf) CloseSettings();
                else if (State == GameStateKind.Paused) Resume();
                else if (State == GameStateKind.Playing || State == GameStateKind.Countdown) Pause();
            }
            if (kb.vKey.wasPressedThisFrame && State != GameStateKind.Paused && State != GameStateKind.Completed)
                Settings.CockpitView = !Settings.CockpitView;
        }

        // the cursor can get unlocked (alt-tab, window manager) - a click in the window locks it again
        bool flying = State == GameStateKind.Playing || State == GameStateKind.Countdown;
        if (flying && Cursor.lockState != CursorLockMode.Locked && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            LockCursor(true);

        if (State == GameStateKind.Playing)
        {
            raceTime += Time.deltaTime;
            // free flight: through the gate, or past it close by (crossing its plane within GatePass of its centre);
            // in training you have to fly through it
            Vector3 pp = player.transform.position;
            bool crossed = !float.IsInfinity(lastShipZ) && (lastShipZ - gatePos.z) * (pp.z - gatePos.z) <= 0f && lastShipZ != pp.z && new Vector2(pp.x - gatePos.x, pp.y - gatePos.y).magnitude < GatePass;
            lastShipZ = pp.z;
            if (crossed) Complete();
        }

        // warning at the edge of the asteroid field
        bool edge = State == GameStateKind.Playing && player.AtBoundary;
        if (edge && messageText.text.Length == 0) { messageText.text = "FIELD BOUNDARY"; boundaryMsg = true; }
        else if (!edge && boundaryMsg) { if (messageText.text == "FIELD BOUNDARY") messageText.text = ""; boundaryMsg = false; }

        if (!hudHidden) UpdateHud();
    }

    void LateUpdate()
    {
        if (planet != null) planet.position = cam.transform.position + planetOffset;
        if (hudHidden) return;
        UpdateCrosshair();
        UpdateGateMarker();
        UpdateThreatArrows();
    }

    // red arrows on the screen edge pointing at enemies that are off-screen (or behind)
    // Enemy fighter icons:
    //  - on screen: corner brackets around the TIE (they tighten as it closes in), a small TIE silhouette
    //    above it and the distance below; chasers (hunting you) pulse
    //  - off screen / behind: at the screen edge a TIE silhouette with a chevron pointing the way + distance
    void UpdateThreatArrows()
    {
        bool show = State == GameStateKind.Playing;
        int used = 0;
        if (show)
        {
            const float margin = 70f;
            Vector2 centre = new Vector2(Screen.width, Screen.height) * 0.5f;
            float ui = canvasRect.rect.width / Mathf.Max(1f, Screen.width);   // screen px -> canvas units
            foreach (var e in field.Enemies)
            {
                if (e == null) continue;
                Vector3 sp = cam.WorldToScreenPoint(e.transform.position);
                bool behind = sp.z < 0f;
                bool onScreen = !behind && sp.x > margin && sp.x < Screen.width - margin && sp.y > margin && sp.y < Screen.height - margin;
                float d = (e.transform.position - player.transform.position).magnitude;
                float near = Mathf.InverseLerp(400f, 40f, d);
                float pulse = e.Hunting ? 0.7f + 0.3f * Mathf.Sin(Time.time * 8f) : 1f;
                Color col = new Color(Danger.r, Danger.g, Danger.b, Mathf.Lerp(0.6f, 1f, near) * pulse);

                var m = ThreatArrow(used++);
                m.gameObject.SetActive(true);
                var brackets = m.GetChild(0) as RectTransform;
                var icon = m.GetChild(1) as RectTransform;
                var chevron = m.GetChild(2) as RectTransform;
                var label = m.GetChild(3).GetComponent<Text>();
                label.text = $"{d:0} m";
                brackets.gameObject.SetActive(onScreen);
                chevron.gameObject.SetActive(!onScreen);
                foreach (var g in m.GetComponentsInChildren<Graphic>()) g.color = g == label ? new Color(1f, 0.62f, 0.55f, col.a * 0.9f) : col;

                Vector2 at;
                if (onScreen)
                {
                    at = sp;
                    // bracket size ~ the fighter's size on screen (with a minimum)
                    float px = e.radius * 2.6f / Mathf.Max(1f, sp.z) * Screen.height / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
                    float size = Mathf.Clamp(px * ui, 34f, 140f);
                    brackets.sizeDelta = Vector2.one * size;
                    brackets.localRotation = Quaternion.identity;
                    icon.anchoredPosition = new Vector2(0f, size * 0.5f + 16f);
                    icon.sizeDelta = Vector2.one * 26f;
                    label.rectTransform.anchoredPosition = new Vector2(0f, -size * 0.5f - 14f);
                    m.localScale = Vector3.one;
                }
                else
                {
                    if (behind) sp = new Vector3(Screen.width - sp.x, Screen.height - sp.y, 0f);
                    Vector2 dir = (Vector2)sp - centre;
                    if (dir.sqrMagnitude < 1f) dir = Vector2.down;
                    float k = Mathf.Min((centre.x - margin) / Mathf.Max(1e-3f, Mathf.Abs(dir.x)), (centre.y - margin) / Mathf.Max(1e-3f, Mathf.Abs(dir.y)));
                    at = centre + dir * k;
                    Vector2 n = dir.normalized;
                    chevron.anchoredPosition = n * 30f;
                    chevron.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(n.y, n.x) * Mathf.Rad2Deg - 90f);
                    icon.anchoredPosition = Vector2.zero;
                    icon.sizeDelta = Vector2.one * 40f;
                    label.rectTransform.anchoredPosition = -n * 36f;
                    m.localScale = Vector3.one * Mathf.Lerp(0.85f, 1.2f, near);
                }
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, at, null, out Vector2 local))
                    m.anchoredPosition = local;
            }
        }
        for (int i = used; i < threatArrows.Count; i++) threatArrows[i].gameObject.SetActive(false);
    }

    static Sprite tieSprite, bracketSprite, chevronSprite;

    RectTransform ThreatArrow(int i)
    {
        if (tieSprite == null) { tieSprite = HudIcons.Tie(); bracketSprite = HudIcons.Brackets(); chevronSprite = HudIcons.Chevron(); }
        while (threatArrows.Count <= i)
        {
            var root = new GameObject("Enemy Icon", typeof(RectTransform)).GetComponent<RectTransform>();
            root.SetParent(canvasRect, false);
            root.sizeDelta = new Vector2(60f, 60f);
            Image Img(string name, Sprite sp, float size)
            {
                var im = new GameObject(name, typeof(RectTransform)).AddComponent<Image>();
                im.rectTransform.SetParent(root, false);
                im.rectTransform.sizeDelta = Vector2.one * size;
                im.sprite = sp;
                im.raycastTarget = false;
                return im;
            }
            Img("Brackets", bracketSprite, 60f).type = Image.Type.Sliced;
            Img("TIE", tieSprite, 30f).preserveAspect = true;
            Img("Chevron", chevronSprite, 22f);
            var label = new GameObject("Distance", typeof(RectTransform)).AddComponent<Text>();
            label.rectTransform.SetParent(root, false);
            label.rectTransform.sizeDelta = new Vector2(120f, 30f);
            label.font = distanceText.font;
            label.fontSize = 18;
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.raycastTarget = false;
            threatArrows.Add(root);
        }
        return threatArrows[i];
    }

    // ------------------------------------------------------------------ marker of point B

    void CreateGateMarker()
    {
        var font = distanceText.font;
        bMarker = new GameObject("Gate Marker", typeof(RectTransform)).GetComponent<RectTransform>();
        bMarker.SetParent(canvasRect, false);
        bMarker.gameObject.layer = canvasRect.gameObject.layer;
        bMarker.sizeDelta = new Vector2(200f, 80f);
        var ring = new GameObject("Ring", typeof(RectTransform)).AddComponent<Image>();
        ring.rectTransform.SetParent(bMarker, false);
        ring.sprite = crosshairFar.GetComponent<Image>().sprite;
        ring.color = new Color(1f, 0.7f, 0.3f, 0.9f);
        ring.rectTransform.sizeDelta = new Vector2(44f, 44f);
        ring.raycastTarget = false;
        bLabel = new GameObject("Label", typeof(RectTransform)).AddComponent<Text>();
        bLabel.rectTransform.SetParent(bMarker, false);
        bLabel.rectTransform.anchoredPosition = new Vector2(0f, -46f);
        bLabel.rectTransform.sizeDelta = new Vector2(240f, 40f);
        bLabel.font = font;
        bLabel.fontSize = 24;
        bLabel.alignment = TextAnchor.MiddleCenter;
        bLabel.color = new Color(1f, 0.78f, 0.45f);
        bLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
        bLabel.raycastTarget = false;
        var arrow = new GameObject("Arrow", typeof(RectTransform)).AddComponent<Text>();
        bArrow = arrow.rectTransform;
        bArrow.SetParent(bMarker, false);
        bArrow.sizeDelta = new Vector2(60f, 60f);
        arrow.font = font;
        arrow.fontSize = 56;
        arrow.text = ">";
        arrow.alignment = TextAnchor.MiddleCenter;
        arrow.color = new Color(1f, 0.7f, 0.3f);
        arrow.raycastTarget = false;
    }

    // nitro bar under the torpedo icons (top left): filled by blue crystals, burnt by SHIFT
    RectTransform nitroFill;
    Image nitroFillImg;
    float nitroPunch;
    static readonly Color NitroColor = new Color(0.4f, 0.85f, 1f);

    void CreateNitroBar()
    {
        if (torpedoIcons == null || torpedoIcons.Length == 0) return;
        var parent = torpedoIcons[0].rectTransform.parent as RectTransform;
        var caption = parent.Find("Torpedo Caption")?.GetComponent<Text>();
        if (caption != null)
        {
            var c = Instantiate(caption, parent);
            c.name = "Nitro Caption";
            c.text = "NITRO  ·  SHIFT";
            c.rectTransform.anchoredPosition = caption.rectTransform.anchoredPosition + new Vector2(0f, -66f);
        }
        var anchorRef = torpedoIcons[0].rectTransform;
        var track = new GameObject("Nitro Track", typeof(RectTransform)).AddComponent<Image>();
        track.rectTransform.SetParent(parent, false);
        track.rectTransform.anchorMin = anchorRef.anchorMin;
        track.rectTransform.anchorMax = anchorRef.anchorMax;
        track.rectTransform.pivot = new Vector2(0f, 0.5f);
        track.rectTransform.anchoredPosition = new Vector2(anchorRef.anchoredPosition.x - anchorRef.sizeDelta.x * 0.5f, anchorRef.anchoredPosition.y - 66f);
        track.rectTransform.sizeDelta = new Vector2(220f, 8f);
        track.color = new Color(1f, 1f, 1f, 0.15f);
        track.raycastTarget = false;

        nitroFillImg = new GameObject("Nitro Fill", typeof(RectTransform)).AddComponent<Image>();
        nitroFill = nitroFillImg.rectTransform;
        nitroFill.SetParent(track.rectTransform, false);
        nitroFill.anchorMin = Vector2.zero;
        nitroFill.anchorMax = new Vector2(0f, 1f);
        nitroFill.offsetMin = nitroFill.offsetMax = Vector2.zero;
        nitroFillImg.material = torpedoIcons[0].material;
        nitroFillImg.color = NitroColor;
        nitroFillImg.raycastTarget = false;
    }

    void UpdateNitroBar(float dt)
    {
        if (nitroFill == null) return;
        float e = player.BoostEnergy;
        nitroFill.anchorMax = new Vector2(e, 1f);
        nitroPunch = Mathf.MoveTowards(nitroPunch, 0f, dt * 3f);
        Color c = NitroColor;
        if (player.Boosting) c = Color.Lerp(NitroColor, new Color(1f, 0.6f, 0.25f), 0.5f + 0.5f * Mathf.Sin(Time.time * 18f));
        else if (e <= 0.005f) c = new Color(1f, 1f, 1f, 0.2f);
        nitroFillImg.color = Color.Lerp(c, Color.white, nitroPunch);
        nitroFill.parent.localScale = new Vector3(1f, 1f + nitroPunch * 0.8f, 1f);
    }

    void CreateLeadMarker()
    {
        var img = new GameObject("Lead Marker", typeof(RectTransform)).AddComponent<Image>();
        leadMarker = img.rectTransform;
        leadMarker.SetParent(crosshairFar.parent, false);
        img.sprite = crosshairNear.GetComponent<Image>().sprite;
        img.material = crosshairNear.GetComponent<Image>().material;
        img.color = Danger;
        img.raycastTarget = false;
        leadMarker.sizeDelta = new Vector2(34f, 34f);

        // missile lock bracket: a big reticle that tightens around the target, red when locked
        var lk = new GameObject("Lock Marker", typeof(RectTransform)).AddComponent<Image>();
        lockMarker = lk.rectTransform;
        lockMarker.SetParent(crosshairFar.parent, false);
        lk.sprite = crosshairFar.GetComponent<Image>().sprite;
        lk.material = crosshairFar.GetComponent<Image>().material;
        lk.raycastTarget = false;

        // minimalist reticle: hide the old ring sprite, draw 4 short ticks around a gap + a small dot
        crosshairFar.GetComponent<Image>().enabled = false;
        for (int i = 0; i < 5; i++)
        {
            var t = new GameObject(i < 4 ? "Tick" : "Dot", typeof(RectTransform)).AddComponent<Image>();
            t.rectTransform.SetParent(crosshairFar, false);
            t.raycastTarget = false;
            t.material = crosshairFar.GetComponent<Image>().material;
            if (i < 4)
            {
                Vector2 d = new[] { Vector2.up, Vector2.right, Vector2.down, Vector2.left }[i];
                t.rectTransform.sizeDelta = d.x != 0f ? new Vector2(12f, 2f) : new Vector2(2f, 12f);
                t.rectTransform.anchoredPosition = d * 15f;
            }
            else t.rectTransform.sizeDelta = new Vector2(3f, 3f);
            reticleTicks[i] = t;
        }

        // kill marker: four red diagonal strokes that pop out around the reticle
        killMarker = new GameObject("Kill Marker", typeof(RectTransform)).GetComponent<RectTransform>();
        killMarker.SetParent(crosshairFar.parent, false);
        for (int i = 0; i < 4; i++)
        {
            var t = new GameObject("Kill Tick", typeof(RectTransform)).AddComponent<Image>();
            t.rectTransform.SetParent(killMarker, false);
            t.rectTransform.sizeDelta = new Vector2(16f, 3f);
            t.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f + 90f * i);
            t.color = Danger;
            t.material = crosshairFar.GetComponent<Image>().material;
            t.raycastTarget = false;
            killTicks[i] = t.rectTransform;
        }
        killMarker.gameObject.SetActive(false);

        // laser heat bar under the reticle
        heatBg = new GameObject("Heat Bar", typeof(RectTransform)).AddComponent<Image>();
        heatBg.rectTransform.SetParent(crosshairFar.parent, false);
        heatBg.rectTransform.sizeDelta = new Vector2(90f, 4f);
        heatBg.color = new Color(1f, 1f, 1f, 0.15f);
        heatBg.raycastTarget = false;
        heatFillImg = new GameObject("Fill", typeof(RectTransform)).AddComponent<Image>();
        heatFill = heatFillImg.rectTransform;
        heatFill.SetParent(heatBg.rectTransform, false);
        heatFill.anchorMin = Vector2.zero;
        heatFill.anchorMax = new Vector2(0f, 1f);
        heatFill.offsetMin = heatFill.offsetMax = Vector2.zero;
        heatFillImg.raycastTarget = false;
    }

    void UpdateGateMarker()
    {
        if (bMarker == null) return;
        bool show = State == GameStateKind.Playing || State == GameStateKind.Countdown;
        bMarker.gameObject.SetActive(show);
        if (!show) return;

        float dist = (gatePos - player.transform.position).magnitude;
        bLabel.text = $"B  {dist:0} m";
        Vector3 sp = cam.WorldToScreenPoint(gatePos);
        bool behind = sp.z < 0f;
        if (behind) sp = new Vector3(Screen.width - sp.x, Screen.height - sp.y, 0f);
        const float margin = 70f;
        bool off = behind || sp.x < margin || sp.x > Screen.width - margin || sp.y < margin || sp.y > Screen.height - margin;
        Vector2 centre = new Vector2(Screen.width, Screen.height) * 0.5f;
        Vector2 dir = (Vector2)sp - centre;
        if (off)
        {
            // pin to the screen edge, pointing towards B
            if (dir.sqrMagnitude < 1f) dir = Vector2.down;
            float k = Mathf.Min((centre.x - margin) / Mathf.Max(1e-3f, Mathf.Abs(dir.x)), (centre.y - margin) / Mathf.Max(1e-3f, Mathf.Abs(dir.y)));
            sp = centre + dir * k;
        }
        bArrow.gameObject.SetActive(off);
        if (off)
        {
            bArrow.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
            bArrow.anchoredPosition = dir.normalized * 40f;
        }
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, sp, null, out Vector2 local))
            bMarker.anchoredPosition = local;
    }

    // ------------------------------------------------------------------ events

    public void PlayerCollided(Vector3 where)
    {
        if (!player.TakeHit()) return;
        chaseCamera.Shake(1.2f);
        vignetteAlpha = 0.85f;
        if (SoundManager.I) SoundManager.Play(SoundManager.I.hit, 1f);
        if (player.shields <= 0) PlayerDestroyed();
    }

    // a Star Destroyer's turbolaser: two shields at once, a heavy jolt
    public void PlayerHitHard(Vector3 where)
    {
        if (!player.TakeHit()) return;
        player.shields = Mathf.Max(0, player.shields - 1);
        chaseCamera.Shake(2.2f);
        vignetteAlpha = 1f;
        Effects.HitSparks(where, new Color(0.5f, 1f, 0.5f));
        if (SoundManager.I) { SoundManager.Play(SoundManager.I.hit, 1f); SoundManager.Play(SoundManager.I.explosion, 0.7f, 0.8f); }
        if (player.shields <= 0) PlayerDestroyed();
    }

    public void PickupCollected(bool shield, Vector3 where)
    {
        if (shield)
        {
            if (player.shields < PlayerShip.MaxShields) player.shields++;
            else bonusPoints += 100;
            if (player.torpedoes < PlayerShip.MaxTorpedoes) player.torpedoes++;
            player.missiles = Mathf.Min(PlayerShip.MaxMissiles, player.missiles + 2);
            Effects.PickupFlash(where, new Color(0.4f, 1f, 0.5f));
            Flash("+1 SHIELD  ·  +1 TORPEDO  ·  +2 MISSILES");
        }
        else
        {
            bonusPoints += 50;
            player.AddNitro(player.nitroPerCrystal);
            nitroPunch = 1f;
            Effects.PickupFlash(where, new Color(0.4f, 0.85f, 1f));
        }
        scorePunch = 1.35f;
        if (SoundManager.I) SoundManager.Play(SoundManager.I.pickup, 0.7f, shield ? 0.8f : 1f + Random.Range(0f, 0.15f));
    }

    public void TargetDestroyed(int points)
    {
        bonusPoints += points;
        GameState.kills++;
        scorePunch = 1.3f;
        chaseCamera.Shake(0.35f);
    }

    public void CameraShake(float s) => chaseCamera.Shake(s);

    // confirmed enemy kill: red X around the reticle + a short confirm sound
    public void EnemyKilled()
    {
        killTime = Time.time;
        if (SoundManager.I) SoundManager.Play(SoundManager.I.click, 0.9f, 0.75f);
    }

    Coroutine flashRoutine;
    void Flash(string t)
    {
        if (flashRoutine != null) StopCoroutine(flashRoutine);
        flashRoutine = StartCoroutine(FlashRoutine(t));
    }

    IEnumerator FlashRoutine(string t)
    {
        messageText.text = t;
        yield return new WaitForSeconds(1.4f);
        messageText.text = "";
    }

    // the tutorial moves gate B in front of the player once the lessons are over
    public void MoveGate(Vector3 pos)
    {
        gatePos = pos;
        startDist = Mathf.Max(50f, (pos - player.transform.position).magnitude);
        if (gate != null) gate.position = pos;
        field.SetGate(pos);
    }

    void Complete()
    {
        State = GameStateKind.Completed;
        player.controlsEnabled = false;
        if (GameState.tutorial)
        {
            GameState.victory = false;
            PlayerPrefs.SetInt("tutorial_done", 1);
            if (SoundManager.I) SoundManager.Play(SoundManager.I.levelComplete, 0.9f);
            completeTitle.text = "TRAINING COMPLETE";
            completeStats.text = $"Time  <b>{Levels.FormatTime(raceTime)}</b>   ·   targets destroyed  <b>{GameState.kills}</b>\n" +
                                 "You're cleared for combat, pilot.\nNext:  <b>" + Levels.All[0].name + "</b>";
            nextButtonText.text = "LEVEL 1";
            field.ClearAll();
            field.TunnelEnabled = false;
            if (tunnelWall) Destroy(tunnelWall.gameObject);
            StartCoroutine(Hyperspace());
            return;
        }
        int bonus = 500 + 250 * player.shields + 100 * player.torpedoes;
        bonusPoints += bonus;
        GameState.score = Score;
        GameState.time = raceTime;
        float prevBest = Levels.BestTime(GameState.level);
        GameState.newRecord = Levels.SaveBestTime(GameState.level, raceTime);
        Levels.SaveBest(GameState.level, GameState.score);
        Levels.Unlocked = GameState.level + 2;
        bool last = GameState.level >= Levels.All.Length - 1;
        GameState.victory = last;
        if (SoundManager.I) SoundManager.Play(SoundManager.I.levelComplete, 0.9f);

        completeTitle.text = last ? "THE BELT IS CONQUERED!" : "LEVEL COMPLETE";
        completeStats.text =
            $"Time  <b>{Levels.FormatTime(raceTime)}</b>{(GameState.newRecord ? "   <color=#FFFFFF>NEW RECORD!</color>" : (prevBest > 0f ? $"   best {Levels.FormatTime(prevBest)}" : ""))}\n" +
            $"Score  <b>{GameState.score}</b>   ·   targets destroyed  <b>{GameState.kills}</b>\n" +
            $"Shields left  <b>{player.shields}</b>   ·   torpedoes left  <b>{player.torpedoes}</b>   (bonus +{bonus})\n" +
            (last ? "All levels completed." : $"Unlocked:  <b>{Levels.All[GameState.level + 1].name}</b>");
        nextButtonText.text = last ? "FINISH" : "NEXT LEVEL";
        field.ClearAll();
        field.TunnelEnabled = false;          // level done - no more tube, no more red wall
        if (tunnelWall) Destroy(tunnelWall.gameObject);
        StartCoroutine(Hyperspace());
    }

    // Hyperspace jump at the end of a level: star streaks, widening FOV, huge acceleration and a white flash
    IEnumerator Hyperspace()
    {
        player.controlsEnabled = false;
        var streaks = Effects.HyperspaceStreaks(chaseCamera.transform);
        float start = player.speed;
        float t = 0f;
        const float Duration = 2.4f;
        while (t < Duration)
        {
            t += Time.deltaTime;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 2.0f, t));
            player.speed = start + k * k * 1400f;
            chaseCamera.extraFov = k * 38f - Mathf.Sin(Mathf.Clamp01(t / 0.4f) * Mathf.PI) * 6f;   // small pull-back, then stretch
            chaseCamera.Shake(0.25f + k * 0.4f);
            if (flash) flash.color = new Color(0.85f, 0.92f, 1f, Mathf.Clamp01((t - 1.9f) / 0.5f));
            yield return null;
        }
        // behind the white flash: the ship is gone, the camera stops, only the plain space background stays
        if (streaks) Destroy(streaks.gameObject);
        player.speed = 0f;
        player.gameObject.SetActive(false);
        chaseCamera.Freeze();
        HideHud();
        LockCursor(false);
        ShowPanel(completePanel, true);
        float f = 1f;
        while (f > 0f)
        {
            f -= Time.unscaledDeltaTime / 0.8f;
            if (flash) flash.color = new Color(0.85f, 0.92f, 1f, Mathf.Max(0f, f));
            yield return null;
        }
    }

    // hides every HUD element except the white flash and the level-complete panel
    void HideHud()
    {
        hudHidden = true;
        var root = completePanel.transform.parent;
        for (int i = 0; i < root.childCount; i++)
        {
            var c = root.GetChild(i);
            if (c == completePanel.transform || (flash && c == flash.transform)) continue;
            c.gameObject.SetActive(false);
        }
        foreach (var dust in chaseCamera.GetComponentsInChildren<ParticleSystem>()) dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    IEnumerator ShowAfter(CanvasGroup p, float s)
    {
        yield return new WaitForSeconds(s);
        LockCursor(false);
        ShowPanel(p, true);
    }

    void PlayerDestroyed()
    {
        State = GameStateKind.Destroyed;
        Effects.Explosion(player.transform.position, 2.5f, false, Vector3.forward * player.speed * 0.5f);
        if (SoundManager.I) SoundManager.Play(SoundManager.I.explosion, 1f, 0.7f);
        chaseCamera.Shake(2f);
        chaseCamera.SetView(false);
        player.Explode();
        player.speed *= 0.15f;
        GameState.score = Score;
        GameState.time = 0f;
        GameState.newRecord = false;
        messageText.text = "SHIP DESTROYED";
        StartCoroutine(ToGameOver());
    }

    IEnumerator ToGameOver()
    {
        yield return new WaitForSeconds(2.8f);
        SceneManager.LoadScene(3);
    }

    // ------------------------------------------------------------------ buttons

    public void Pause()
    {
        stateBeforePause = State;
        State = GameStateKind.Paused;
        Time.timeScale = 0f;
        LockCursor(false);
        ShowPanel(pausePanel, true);
    }

    public void Resume()
    {
        State = stateBeforePause;
        Time.timeScale = 1f;
        LockCursor(true);
        ShowPanel(pausePanel, false);
    }

    public void OpenSettings()
    {
        ShowPanel(pausePanel, false);
        ShowPanel(settingsPanel, true);
    }

    public void CloseSettings()
    {
        ShowPanel(settingsPanel, false);
        ShowPanel(pausePanel, true);
    }

    public void Restart()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(1);
    }

    public void Next()
    {
        if (GameState.victory) { SceneManager.LoadScene(3); return; }
        if (GameState.tutorial) { GameState.tutorial = false; GameState.level = 0; SceneManager.LoadScene(1); return; }
        GameState.level++;
        SceneManager.LoadScene(1);
    }

    public void MainMenu()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(0);
    }

    static void ShowPanel(CanvasGroup p, bool v)
    {
        if (p == null) return;
        p.gameObject.SetActive(v);
        p.alpha = v ? 1f : 0f;
        p.interactable = v;
        p.blocksRaycasts = v;
    }

    static void LockCursor(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }

    // ------------------------------------------------------------------ HUD

    void UpdateHud()
    {
        float dt = Time.unscaledDeltaTime;
        int s = Score;
        scoreText.text = Levels.FormatTime(raceTime);   // the big number top-right is the race clock
        scorePunch = Mathf.MoveTowards(scorePunch, 1f, dt * 2f);
        scoreText.rectTransform.localScale = Vector3.one * scorePunch;

        float dist = (gatePos - player.transform.position).magnitude;
        float progress = Mathf.Clamp01(1f - dist / startDist);
        progressFill.anchorMax = new Vector2(progress, 1f);
        distanceText.text = $"TO B  {dist:0} m   ·   {player.speed:0} m/s   ·   NITRO {player.BoostEnergy * 100f:0}%   ·   MISSILES {player.missiles}{(player.Overheated ? "   ·   <color=#FF6650>LASERS OVERHEATED</color>" : "")}";

        for (int i = 0; i < shieldIcons.Length; i++)
        {
            bool on = i < player.shields;
            var c = on ? Pale : new Color(1f, 1f, 1f, 0.15f);
            if (on && player.shields == 1) c = Color.Lerp(Danger, Pale, Mathf.PingPong(Time.time * 3f, 1f));
            shieldIcons[i].color = c;
        }
        for (int i = 0; i < torpedoIcons.Length; i++)
            torpedoIcons[i].color = i < player.torpedoes ? Accent : new Color(1f, 1f, 1f, 0.15f);
        UpdateNitroBar(dt);

        vignetteAlpha = Mathf.MoveTowards(vignetteAlpha,
            player.shields == 1 && State == GameStateKind.Playing ? 0.18f + 0.1f * Mathf.Sin(Time.time * 4f) : 0f, dt * 1.5f);
        if (vignette) vignette.color = new Color(1f, 0.1f, 0.05f, vignetteAlpha);

        avgDt = Mathf.Lerp(avgDt, dt, 0.05f);
        if (fpsText && Settings.ShowFps) fpsText.text = $"{1f / Mathf.Max(1e-4f, avgDt):0} FPS";

        if (countdownText.text.Length > 0)
            countdownText.rectTransform.localScale = Vector3.one * (1f + 0.3f * Mathf.Repeat(Time.time / 0.8f, 1f));

        if (player.cockpit != null && player.cockpit.isActiveAndEnabled)
            player.cockpit.UpdateInstruments(player.speed, player.shields, PlayerShip.MaxShields, progress, s, targetInLine, player.Roll);
    }

    // Battlefront-style reticle:
    //  - centre reticle = where the nose (and the lasers) point
    //  - the dot = current virtual stick deflection
    //    (push the dot towards where you want to go; the further, the harder the turn)
    //  - red lead marker in front of an enemy = where to shoot; the reticle turns red when you're on it
    void UpdateCrosshair()
    {
        bool visible = State == GameStateKind.Playing || State == GameStateKind.Countdown;
        crosshairFar.gameObject.SetActive(visible);
        crosshairNear.gameObject.SetActive(false);   // its 4 chevrons cluttered the view - the dot + line show the stick
        aimMarker.gameObject.SetActive(visible);
        aimLine.gameObject.SetActive(visible);
        if (!visible)
        {
            if (leadMarker) leadMarker.gameObject.SetActive(false);
            if (lockMarker) lockMarker.gameObject.SetActive(false);
            if (heatBg) heatBg.gameObject.SetActive(false);
            return;
        }

        Vector3 start = player.transform.position;
        Vector3 dir = player.AimDirection;
        Place(crosshairFar, start + player.pivot.forward * player.aimDistance);
        Vector2 centre = crosshairFar.anchoredPosition;

        // stick dot
        Vector2 dot = centre + player.Stick * StickRadius;
        aimMarker.anchoredPosition = dot;
        Vector2 d = dot - centre;
        float len = d.magnitude;
        aimLine.anchoredPosition = (centre + dot) * 0.5f;
        aimLine.sizeDelta = new Vector2(Mathf.Max(0f, len - 30f), 1.5f);
        aimLine.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        aimLine.GetComponent<Graphic>().color = new Color(1f, 1f, 1f, Mathf.Clamp01((len - 30f) / 40f) * 0.4f);

        // lead marker of the enemy closest to the line of sight
        bool lead = field.FindLead(start, player.pivot.forward, player.Velocity, player.laserSpeed, 35f, out Vector3 leadPos);
        bool onLead = lead && Vector3.Angle(player.pivot.forward, leadPos - start) < player.assistAngle;
        if (leadMarker)
        {
            leadMarker.gameObject.SetActive(lead);
            if (lead)
            {
                Place(leadMarker, leadPos);
                float pulse = onLead ? 1.15f + 0.1f * Mathf.Sin(Time.time * 20f) : 1f;
                leadMarker.localScale = Vector3.one * pulse;
                leadMarker.Rotate(0f, 0f, 90f * Time.deltaTime);
            }
        }

        // missile lock bracket
        if (lockMarker)
        {
            var lt = player.LockTarget;
            lockMarker.gameObject.SetActive(lt != null);
            if (lt != null)
            {
                Place(lockMarker, lt.transform.position);
                float lockK = player.LockProgress;
                lockMarker.sizeDelta = Vector2.one * Mathf.Lerp(110f, 52f, lockK);
                lockMarker.GetComponent<Graphic>().color = player.Locked
                    ? Color.Lerp(Danger, Color.white, 0.5f + 0.5f * Mathf.Sin(Time.time * 16f))
                    : new Color(1f, 0.7f, 0.3f, 0.5f + 0.5f * lockK);
                lockMarker.Rotate(0f, 0f, (player.Locked ? 0f : 140f) * Time.deltaTime);
                if (player.Locked) lockMarker.localRotation = Quaternion.Euler(0f, 0f, 45f);
            }
        }

        // laser heat
        if (heatBg)
        {
            heatBg.rectTransform.anchoredPosition = centre + new Vector2(0f, -58f);
            heatBg.gameObject.SetActive(player.Heat > 0.01f || player.Overheated);
            heatFill.anchorMax = new Vector2(player.Heat, 1f);
            heatFillImg.color = player.Overheated
                ? Color.Lerp(Danger, Color.white, Mathf.PingPong(Time.time * 6f, 1f))
                : Color.Lerp(Pale, new Color(1f, 0.55f, 0.2f), Mathf.InverseLerp(0.5f, 1f, player.Heat));
        }

        targetInLine = onLead || field.TargetInLine(start, dir, 220f);
        // minimalist reticle: ticks pull in slightly and turn red when a target is in the line of fire
        Color k = targetInLine ? Danger : new Color(Pale.r, Pale.g, Pale.b, 0.85f);
        crosshairFar.localRotation = Quaternion.identity;
        crosshairFar.localScale = Vector3.one;
        for (int i = 0; i < reticleTicks.Length; i++)
        {
            var t = reticleTicks[i];
            if (t == null) continue;
            t.color = Color.Lerp(t.color, k, 0.35f);
            if (i < 4)
            {
                Vector2 td = new[] { Vector2.up, Vector2.right, Vector2.down, Vector2.left }[i];
                t.rectTransform.anchoredPosition = Vector2.Lerp(t.rectTransform.anchoredPosition, td * (targetInLine ? 11f : 15f), 0.3f);
            }
        }

        // kill marker animation (0.5 s): pops out from the centre and fades
        if (killMarker)
        {
            float age = Time.time - killTime;
            bool on = age < 0.5f;
            killMarker.gameObject.SetActive(on);
            if (on)
            {
                killMarker.anchoredPosition = centre;
                float e = 1f - Mathf.Pow(1f - age / 0.5f, 3f);
                for (int i = 0; i < 4; i++)
                {
                    float ang = (45f + 90f * i) * Mathf.Deg2Rad;
                    killTicks[i].anchoredPosition = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * Mathf.Lerp(14f, 26f, e);
                    killTicks[i].GetComponent<Image>().color = new Color(Danger.r, Danger.g, Danger.b, 1f - Mathf.Pow(age / 0.5f, 2f));
                }
                killMarker.localScale = Vector3.one * (age < 0.06f ? 1.25f : 1f);
            }
        }
    }

    void Place(RectTransform rt, Vector3 world)
    {
        Vector3 sp = cam.WorldToScreenPoint(world);
        if (sp.z < 0f) return;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, sp, null, out Vector2 local))
            rt.anchoredPosition = local;
    }
}
