using UnityEngine;

// Plays sound effects and music. A single instance survives scene changes, so the music never stops.
public class SoundManager : MonoBehaviour
{
    public static SoundManager I { get; private set; }

    public AudioClip music, laser, torpedo, explosion, hit, click, hover, pickup, levelComplete, countdown, go, flyby;
    public AudioClip menuMusic;              // main menu theme (the game scenes keep "music")
    public AudioClip[] asteroidExplosions;   // a rock breaking up - one picked at random (never the same twice in a row)
    int lastRock = -1;

    public AudioClip AsteroidExplosion()
    {
        if (asteroidExplosions == null || asteroidExplosions.Length == 0) return explosion;
        int i = Random.Range(0, asteroidExplosions.Length);
        if (i == lastRock && asteroidExplosions.Length > 1) i = (i + 1) % asteroidExplosions.Length;
        lastRock = i;
        return asteroidExplosions[i] != null ? asteroidExplosions[i] : explosion;
    }

    AudioSource musicSource;
    AudioSource sfxSource;
    AudioLowPassFilter sfxFilter;
    float muffleTarget = 22000f;

    // Inside the cockpit the outside world is heard through the hull: effects are low-passed (music is not)
    public const float MuffledCutoff = 1100f;
    public static void Muffle(bool on) { if (I) I.muffleTarget = on ? MuffledCutoff : 22000f; }

    void Update()
    {
        if (sfxFilter == null) return;
        // exponential glide in the log domain sounds natural when the view switches
        float c = Mathf.Exp(Mathf.Lerp(Mathf.Log(sfxFilter.cutoffFrequency), Mathf.Log(muffleTarget), 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime)));
        sfxFilter.cutoffFrequency = c;
        sfxFilter.enabled = c < 21000f;
    }

    void Awake()
    {
        if (I != null && I != this)
        {
            Destroy(gameObject);
            return;
        }
        I = this;
        DontDestroyOnLoad(gameObject);

        musicSource = gameObject.AddComponent<AudioSource>();
        musicSource.clip = music;
        musicSource.loop = true;
        musicSource.playOnAwake = false;
        // effects live on a child object so the cockpit filter does not touch the music
        var sfx = new GameObject("SFX");
        sfx.transform.SetParent(transform, false);
        sfxSource = sfx.AddComponent<AudioSource>();
        sfxSource.playOnAwake = false;
        sfxFilter = sfx.AddComponent<AudioLowPassFilter>();
        sfxFilter.cutoffFrequency = 22000f;
        sfxFilter.lowpassResonanceQ = 1.2f;
        sfxFilter.enabled = false;

        Settings.Changed += Refresh;
        Refresh();
        PlayMusicFor(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += SceneChanged;
    }

    void OnDestroy()
    {
        if (I == this)
        {
            Settings.Changed -= Refresh;
            UnityEngine.SceneManagement.SceneManager.activeSceneChanged -= SceneChanged;
        }
    }

    void SceneChanged(UnityEngine.SceneManagement.Scene from, UnityEngine.SceneManagement.Scene to) => PlayMusicFor(to.buildIndex);

    // the editor keeps static fields between Play sessions (domain reload is off) - start clean every time
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => I = null;

    void Refresh()
    {
        if (musicSource != null) musicSource.volume = Settings.MusicVolume * 0.55f;
    }

    // the menu (scene 0) has its own theme, every other scene the game music; switching only when it changes
    void PlayMusicFor(int scene)
    {
        if (musicSource == null) return;
        var clip = scene == 0 && menuMusic != null ? menuMusic : music;
        // only one music track at a time: silence anything else still playing the menu theme or the level music
        foreach (var a in FindObjectsByType<AudioSource>(FindObjectsInactive.Include))
            if (a != musicSource && a != null && a.isPlaying && (a.clip == music || a.clip == menuMusic)) a.Stop();
        if (musicSource.clip == clip && musicSource.isPlaying) return;
        musicSource.Stop();
        musicSource.clip = clip;
        musicSource.Play();
    }

    public static void Play(AudioClip c, float volume = 1f, float pitch = 1f)
    {
        if (I == null || c == null) return;
        I.sfxSource.pitch = pitch;
        I.sfxSource.PlayOneShot(c, volume * Settings.SfxVolume);
    }

    public static void Click() { if (I) Play(I.click, 0.8f); }
    public static void Hover() { if (I) Play(I.hover, 0.6f); }
}
