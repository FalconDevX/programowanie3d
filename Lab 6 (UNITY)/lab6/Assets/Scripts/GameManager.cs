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

    public int Score => Mathf.RoundToInt(Mathf.Max(0f, player.Z) * 0.5f) + bonusPoints;

    void Start()
    {
        Time.timeScale = 1f;
        GameState.level = Mathf.Clamp(GameState.level, 0, Levels.All.Length - 1);
        level = Levels.All[GameState.level];
        GameState.kills = 0;
        GameState.victory = false;
        cam = chaseCamera.GetComponent<Camera>();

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
        }

        player.speed = level.speed;
        player.field = field;
        player.shields = PlayerShip.MaxShields;
        player.torpedoes = PlayerShip.MaxTorpedoes;
        chaseCamera.target = player;
        field.Init(level, player, this, chaseCamera.transform);
        if (Effects.I != null) Effects.SpaceDust(chaseCamera.transform, Effects.I.particleMaterial);

        // finish gate - fixed in the middle of the asteroid field at the end of the route
        Instantiate(finishGatePrefab, new Vector3(0f, 0f, level.length), Quaternion.identity);

        levelText.text = $"LEVEL {GameState.level + 1}/{Levels.All.Length}  ·  {level.name}";
        ShowPanel(pausePanel, false);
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
        player.controlsEnabled = true;
        messageText.text = level.name + "\n<size=30>" + level.description + "</size>";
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
                if (State == GameStateKind.Paused) Resume();
                else if (State == GameStateKind.Playing || State == GameStateKind.Countdown) Pause();
            }
            if (kb.vKey.wasPressedThisFrame && State != GameStateKind.Paused)
                Settings.CockpitView = !Settings.CockpitView;
        }

        // the cursor can get unlocked (alt-tab, window manager) - a click in the window locks it again
        bool flying = State == GameStateKind.Playing || State == GameStateKind.Countdown;
        if (flying && Cursor.lockState != CursorLockMode.Locked && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            LockCursor(true);

        if (State == GameStateKind.Playing && player.Z >= level.length) Complete();

        // warning at the edge of the asteroid field
        bool edge = State == GameStateKind.Playing && player.AtBoundary;
        if (edge && messageText.text.Length == 0) { messageText.text = "FIELD BOUNDARY"; boundaryMsg = true; }
        else if (!edge && boundaryMsg) { if (messageText.text == "FIELD BOUNDARY") messageText.text = ""; boundaryMsg = false; }

        // completed level: the starfighter speeds up and flies away

        UpdateHud();
    }

    void LateUpdate()
    {
        if (planet != null) planet.position = cam.transform.position + planetOffset;
        UpdateCrosshair();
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

    public void PickupCollected(bool shield, Vector3 where)
    {
        if (shield)
        {
            if (player.shields < PlayerShip.MaxShields) player.shields++;
            else bonusPoints += 100;
            if (player.torpedoes < PlayerShip.MaxTorpedoes) player.torpedoes++;
            Effects.PickupFlash(where, new Color(0.4f, 1f, 0.5f));
            Flash("+1 SHIELD  ·  +1 TORPEDO");
        }
        else
        {
            bonusPoints += 50;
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

    void Complete()
    {
        State = GameStateKind.Completed;
        player.controlsEnabled = false;
        int bonus = 500 + 250 * player.shields + 100 * player.torpedoes;
        bonusPoints += bonus;
        GameState.score = Score;
        GameState.newRecord = Levels.SaveBest(GameState.level, GameState.score);
        Levels.Unlocked = GameState.level + 2;
        bool last = GameState.level >= Levels.All.Length - 1;
        GameState.victory = last;
        if (SoundManager.I) SoundManager.Play(SoundManager.I.levelComplete, 0.9f);

        completeTitle.text = last ? "THE BELT IS CONQUERED!" : "LEVEL COMPLETE";
        completeStats.text =
            $"Score  <b>{GameState.score}</b>{(GameState.newRecord ? "   <color=#FFFFFF>NEW RECORD!</color>" : "")}\n" +
            $"Targets destroyed  <b>{GameState.kills}</b>\n" +
            $"Shields left  <b>{player.shields}</b>   ·   torpedoes left  <b>{player.torpedoes}</b>   (bonus +{bonus})\n" +
            (last ? "All levels completed." : $"Unlocked:  <b>{Levels.All[GameState.level + 1].name}</b>");
        nextButtonText.text = last ? "FINISH" : "NEXT LEVEL";
        field.ClearAll();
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
        if (streaks) streaks.Stop();
        player.speed = start;
        chaseCamera.extraFov = 0f;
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
        GameState.newRecord = Levels.SaveBest(GameState.level, GameState.score);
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

    public void Restart()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(1);
    }

    public void Next()
    {
        if (GameState.victory) { SceneManager.LoadScene(3); return; }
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
        shownScore = (int)Mathf.MoveTowards(shownScore, s, Mathf.Abs(s - shownScore) * dt * 8f + 1);
        scoreText.text = shownScore.ToString("N0").Replace(',', ' ');
        scorePunch = Mathf.MoveTowards(scorePunch, 1f, dt * 2f);
        scoreText.rectTransform.localScale = Vector3.one * scorePunch;

        float progress = Mathf.Clamp01(player.Z / level.length);
        progressFill.anchorMax = new Vector2(progress, 1f);
        distanceText.text = $"{Mathf.Min(player.Z, level.length):0} / {level.length:0} m";

        for (int i = 0; i < shieldIcons.Length; i++)
        {
            bool on = i < player.shields;
            var c = on ? Pale : new Color(1f, 1f, 1f, 0.15f);
            if (on && player.shields == 1) c = Color.Lerp(Danger, Pale, Mathf.PingPong(Time.time * 3f, 1f));
            shieldIcons[i].color = c;
        }
        for (int i = 0; i < torpedoIcons.Length; i++)
            torpedoIcons[i].color = i < player.torpedoes ? Accent : new Color(1f, 1f, 1f, 0.15f);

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

    void UpdateCrosshair()
    {
        bool visible = State == GameStateKind.Playing || State == GameStateKind.Countdown;
        crosshairFar.gameObject.SetActive(visible);
        crosshairNear.gameObject.SetActive(false);   // replaced by the nose dot + line
        aimMarker.gameObject.SetActive(visible);
        aimLine.gameObject.SetActive(visible);
        if (!visible) return;

        Vector3 start = player.transform.position;
        Vector3 dir = player.AimDirection;
        targetInLine = field.TargetInLine(start, dir, 220f);
        // big reticle = where the mouse is aiming (the ship turns towards it, like War Thunder's mouse aim)
        Place(crosshairFar, start + player.AimRotation * Vector3.forward * player.aimDistance);
        // white dot = where the ship's nose points right now; it chases the crosshair as the ship turns
        Place(aimMarker, start + player.pivot.forward * player.aimDistance);
        // thin line connecting the nose dot with the crosshair
        Vector2 a0 = aimMarker.anchoredPosition, a1 = crosshairFar.anchoredPosition;
        Vector2 d = a1 - a0;
        float len = d.magnitude;
        aimLine.anchoredPosition = (a0 + a1) * 0.5f;
        aimLine.sizeDelta = new Vector2(Mathf.Max(0f, len - 70f), 1.5f);   // stop short of the reticle ring
        aimLine.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        var lg = aimLine.GetComponent<Graphic>();
        lg.color = new Color(1f, 1f, 1f, Mathf.Clamp01((len - 70f) / 60f) * 0.55f);

        Color k = targetInLine ? Danger : Pale;
        var a = crosshairFar.GetComponent<Graphic>();
        a.color = Color.Lerp(a.color, k, 0.35f);
        float sc = targetInLine ? 0.85f + 0.08f * Mathf.Sin(Time.time * 18f) : 1f;
        crosshairFar.localScale = Vector3.Lerp(crosshairFar.localScale, Vector3.one * sc, 0.3f);
        crosshairFar.Rotate(0f, 0f, (targetInLine ? 120f : 15f) * Time.deltaTime);
    }

    void Place(RectTransform rt, Vector3 world)
    {
        Vector3 sp = cam.WorldToScreenPoint(world);
        if (sp.z < 0f) return;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, sp, cam, out Vector2 local))
            rt.anchoredPosition = local;
    }
}
