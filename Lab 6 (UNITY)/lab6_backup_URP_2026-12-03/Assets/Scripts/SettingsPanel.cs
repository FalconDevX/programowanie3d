using UnityEngine;
using UnityEngine.UI;

// Settings panel - binds the controls to the Settings class (saved to PlayerPrefs immediately).
public class SettingsPanel : MonoBehaviour
{
    public Slider master, music, sfx, sensitivity;
    public Text masterValue, musicValue, sfxValue, sensitivityValue;
    public Toggle fullscreen, invertY, cockpit, fps, unlockAll;
    public Text qualityText, viewText;

    bool loading;

    void Awake()
    {
        master.onValueChanged.AddListener(v => { if (!loading) Settings.MasterVolume = v; Describe(); });
        music.onValueChanged.AddListener(v => { if (!loading) Settings.MusicVolume = v; Describe(); });
        sfx.onValueChanged.AddListener(v => { if (!loading) Settings.SfxVolume = v; Describe(); });
        sensitivity.onValueChanged.AddListener(v => { if (!loading) Settings.MouseSensitivity = v; Describe(); });
        fullscreen.onValueChanged.AddListener(v => { if (!loading) { Settings.Fullscreen = v; SoundManager.Click(); Applying(); } });
        invertY.onValueChanged.AddListener(v => { if (!loading) { Settings.InvertY = v; SoundManager.Click(); } });
        cockpit.onValueChanged.AddListener(v => { if (!loading) { Settings.CockpitView = v; SoundManager.Click(); } });
        fps.onValueChanged.AddListener(v => { if (!loading) { Settings.ShowFps = v; SoundManager.Click(); } });
        if (unlockAll) unlockAll.onValueChanged.AddListener(v => { if (!loading) { Settings.UnlockAll = v; SoundManager.Click(); RefreshMenu(); } });
    }

    // the level cards behind the panel show the new lock state right away
    static void RefreshMenu()
    {
        var menu = FindAnyObjectByType<MainMenu>();
        if (menu) menu.RefreshCards();
    }

    void OnEnable() => Load();

    void Load()
    {
        loading = true;
        master.value = Settings.MasterVolume;
        music.value = Settings.MusicVolume;
        sfx.value = Settings.SfxVolume;
        sensitivity.value = Settings.MouseSensitivity;
        fullscreen.isOn = Settings.Fullscreen;
        invertY.isOn = Settings.InvertY;
        cockpit.isOn = Settings.CockpitView;
        fps.isOn = Settings.ShowFps;
        if (unlockAll) unlockAll.isOn = Settings.UnlockAll;
        loading = false;
        Describe();
    }

    void Describe()
    {
        masterValue.text = Mathf.RoundToInt(master.value * 100) + "%";
        musicValue.text = Mathf.RoundToInt(music.value * 100) + "%";
        sfxValue.text = Mathf.RoundToInt(sfx.value * 100) + "%";
        sensitivityValue.text = sensitivity.value.ToString("0.0") + "×";
        qualityText.text = Settings.QualityNames[Settings.Quality];
        if (viewText) viewText.text = Settings.ViewNames[Settings.ViewDistance];
    }

    public void QualityPrev() { int n = Settings.QualityNames.Length; Settings.Quality = (Settings.Quality + n - 1) % n; Describe(); Applying(); }
    public void QualityNext() { Settings.Quality = (Settings.Quality + 1) % Settings.QualityNames.Length; Describe(); Applying(); }

    public void ViewPrev() { int n = Settings.ViewNames.Length; Settings.ViewDistance = (Settings.ViewDistance + n - 1) % n; Describe(); SoundManager.Click(); }
    public void ViewNext() { Settings.ViewDistance = (Settings.ViewDistance + 1) % Settings.ViewNames.Length; Describe(); SoundManager.Click(); }

    // graphics changed - a short loading screen hides the pipeline switch / shader compile
    void Applying() => ShaderWarmup.ApplyingSettings(qualityText.font);

    public void ResetDefaults()
    {
        Settings.ResetDefaults();
        Load();
        RefreshMenu();
    }
}
