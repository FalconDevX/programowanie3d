using UnityEngine;

// Game settings stored in PlayerPrefs. Changing any value applies it immediately.
public static class Settings
{
    public static event System.Action Changed;

    public static readonly string[] QualityNames = { "LOW", "MEDIUM", "HIGH", "ULTRA" };
    // how far out the asteroid field is built around the ship (MAX shows almost the whole field - heavy)
    public static readonly string[] ViewNames = { "SHORT", "NORMAL", "FAR", "MAX" };
    public static readonly float[] ViewScale = { 0.7f, 1f, 1.45f, 2.1f };
    public static int ViewDistance { get => Mathf.Clamp(PlayerPrefs.GetInt("set_view", 1), 0, ViewNames.Length - 1); set { PlayerPrefs.SetInt("set_view", Mathf.Clamp(value, 0, ViewNames.Length - 1)); cachedView = -1; Apply(); } }
    static int cachedView = -1;   // read every frame by the field streaming - no PlayerPrefs lookups there
    public static float ViewMultiplier { get { if (cachedView < 0) cachedView = ViewDistance; return ViewScale[cachedView]; } }

    public static float MasterVolume { get => PlayerPrefs.GetFloat("set_master", 0.8f); set => SetFloat("set_master", value); }
    public static float MusicVolume { get => PlayerPrefs.GetFloat("set_music", 0.6f); set => SetFloat("set_music", value); }
    public static float SfxVolume { get => PlayerPrefs.GetFloat("set_sfx", 0.8f); set => SetFloat("set_sfx", value); }
    // mouse sensitivity: how fast mouse movement turns the aim direction
    public static float MouseSensitivity { get => PlayerPrefs.GetFloat("set_sensitivity", 1.0f); set => SetFloat("set_sensitivity", value); }
    public static int Quality { get => Mathf.Clamp(PlayerPrefs.GetInt("set_quality", 2), 0, QualityNames.Length - 1); set { PlayerPrefs.SetInt("set_quality", Mathf.Clamp(value, 0, QualityNames.Length - 1)); Apply(); } }
    public static bool Fullscreen { get => PlayerPrefs.GetInt("set_fullscreen", 0) == 1; set { PlayerPrefs.SetInt("set_fullscreen", value ? 1 : 0); Apply(true); } }
    public static bool InvertY { get => PlayerPrefs.GetInt("set_invert_y", 0) == 1; set { PlayerPrefs.SetInt("set_invert_y", value ? 1 : 0); Apply(); } }
    public static bool CockpitView { get => PlayerPrefs.GetInt("set_cockpit", 0) == 1; set { PlayerPrefs.SetInt("set_cockpit", value ? 1 : 0); Apply(); } }
    public static bool ShowFps { get => PlayerPrefs.GetInt("set_fps", 0) == 1; set { PlayerPrefs.SetInt("set_fps", value ? 1 : 0); Apply(); } }
    // every level can be picked in the menu (the earned progress itself is kept - switching it off restores it)
    public static bool UnlockAll { get => PlayerPrefs.GetInt("set_unlock_all", 0) == 1; set { PlayerPrefs.SetInt("set_unlock_all", value ? 1 : 0); Apply(); } }

    static void SetFloat(string key, float v)
    {
        PlayerPrefs.SetFloat(key, v);
        Apply();
    }

    public static void ResetDefaults()
    {
        foreach (var k in new[] { "set_master", "set_music", "set_sfx", "set_sensitivity", "set_quality", "set_invert_y", "set_fps", "set_cockpit", "set_view", "set_unlock_all" })
            PlayerPrefs.DeleteKey(k);
        cachedView = -1;
        Fullscreen = false;
    }

    public static void Apply(bool screen = false)
    {
        AudioListener.volume = MasterVolume;
        int unityLevel = Quality >= 2 ? QualitySettings.names.Length - 1 : 0;
        if (QualitySettings.GetQualityLevel() != unityLevel) QualitySettings.SetQualityLevel(unityLevel, true);
        // the whole field exists from the start now - view distance = how far the rocks keep their detail / stay drawn
        QualitySettings.lodBias = (Quality >= 2 ? 2f : 1f) * ViewMultiplier;
        // sharp textures at grazing angles (rock surfaces, the destroyers' hull plating)
        QualitySettings.anisotropicFiltering = Quality >= 2 ? AnisotropicFiltering.ForceEnable : AnisotropicFiltering.Enable;
        if (screen)
        {
            if (Fullscreen)
            {
                var r = Screen.currentResolution;
                Screen.SetResolution(r.width, r.height, FullScreenMode.FullScreenWindow);
            }
            else
            {
                Screen.SetResolution(1600, 900, FullScreenMode.Windowed);
            }
        }
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        Apply(Screen.fullScreen != Fullscreen);
    }
}
