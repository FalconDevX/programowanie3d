using UnityEngine;

// Plays sound effects and music. A single instance survives scene changes, so the music never stops.
public class SoundManager : MonoBehaviour
{
    public static SoundManager I { get; private set; }

    public AudioClip laser, torpedo, explosion, hit, click, hover, pickup, levelComplete, countdown, go, flyby;
    public AudioClip menuMusic;              // main menu theme (scene 0 only)

    // level music: Star Wars score pieces in Assets/Resources/Music, a short playlist per level (played in turn, then from the top)
    static readonly string[] TrainingMusic = { "12_Mandalorian" };
    static readonly string[][] LevelMusic =
    {
        new[] { "01_FlyingWithChewie", "02_AdventuresOfHan" },        // 1 LAUNCH ORBIT
        new[] { "04_AsteroidField", "03_KesselRun" },                 // 2 ASTEROID BELT
        new[] { "07_TIEFighterAttack", "06_TheFalcon" },              // 3 PATROL
        new[] { "05_ScherzoForXWings", "09_SpeederBikeChase" },       // 4 SQUADRON
        new[] { "11_DuelOfTheFates", "10_MarchOfTheResistance" },     // 5 BELT CORE
        new[] { "08_ThroneRoom", "11_DuelOfTheFates" },               // 6 SHATTERED WORLD
    };
    string[] playlist;     // the level playlist now playing (null = menu theme)
    int track;
    float trackStart;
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
        // a level track has ended (not paused: a finished clip rewinds to 0) - the next one in the playlist
        if (playlist != null && musicSource != null && !musicSource.isPlaying && musicSource.time == 0f && !AudioListener.pause
            && Time.unscaledTime - trackStart > 2f)   // a streamed clip may need a moment to start
            PlayTrack((track + 1) % playlist.Length);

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
        musicSource.loop = true;
        musicSource.playOnAwake = false;
        // effects live on a child object so the cockpit filter does not touch the music
        var sfx = new GameObject("SFX");
        sfx.transform.SetParent(transform, false);
        sfxSource = sfx.AddComponent<AudioSource>();
        sfxSource.playOnAwake = false;
        // a pool of voices: every effect plays on its own source with its own pitch (one shared source re-pitched
        // everything already playing). Same GameObject, so the cockpit muffle filter still applies to all.
        voices = new AudioSource[16];
        for (int v = 0; v < voices.Length; v++) { voices[v] = sfx.AddComponent<AudioSource>(); voices[v].playOnAwake = false; }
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

    // the menu (scene 0) has its own theme, the game scene (1) the playlist of the level being flown;
    // the other scenes (instructions, game over) keep whatever is playing. Switching only when it changes.
    void PlayMusicFor(int scene)
    {
        if (musicSource == null) return;
        // only one music track at a time: silence any other source still playing the menu theme
        foreach (var a in FindObjectsByType<AudioSource>(FindObjectsInactive.Include))
            if (a != musicSource && a != null && a.isPlaying && a.clip == menuMusic) a.Stop();

        if (scene == 0)
        {
            playlist = null;
            if (musicSource.clip == menuMusic && musicSource.isPlaying) return;
            musicSource.Stop();
            musicSource.loop = true;
            musicSource.clip = menuMusic;
            musicSource.Play();
            return;
        }
        if (scene != 1 && musicSource.isPlaying) return;

        var list = GameState.tutorial ? TrainingMusic : LevelMusic[Mathf.Clamp(GameState.level, 0, LevelMusic.Length - 1)];
        if (list == playlist && musicSource.isPlaying) return;   // restarting the same level: the music runs on
        playlist = list;
        PlayTrack(0);
    }

    void PlayTrack(int i)
    {
        track = i;
        trackStart = Time.unscaledTime;
        var clip = Resources.Load<AudioClip>("Music/" + playlist[i]);
        musicSource.Stop();
        musicSource.loop = playlist.Length == 1;
        musicSource.clip = clip;
        if (clip == null) { Debug.LogWarning("SoundManager: missing music Resources/Music/" + playlist[i]); playlist = null; return; }
        musicSource.Play();
    }

    AudioSource[] voices;
    int nextVoice;
    float lastRockTime = -10f;
    float rockDuckUntil;

    public static void Play(AudioClip c, float volume = 1f, float pitch = 1f)
    {
        if (I == null || c == null) return;
        if (I.voices == null) { I.sfxSource.pitch = pitch; I.sfxSource.PlayOneShot(c, volume * Settings.SfxVolume); return; }
        // a free voice, else steal the one playing the longest
        AudioSource src = null;
        for (int k = 0; k < I.voices.Length && src == null; k++)
        {
            var v = I.voices[(I.nextVoice + k) % I.voices.Length];
            if (!v.isPlaying) src = v;
        }
        if (src == null) src = I.voices[I.nextVoice];
        I.nextVoice = (I.nextVoice + 1) % I.voices.Length;
        src.clip = c;
        src.pitch = pitch;
        src.volume = volume * Settings.SfxVolume;
        src.Play();
    }

    // rock break-ups: throttled (a torpedo blast takes out dozens of rocks at once - one boom every ~0.25 s is
    // plenty) and at most 3 still ringing; quieter while the seismic charge plays
    public static void PlayRock(AudioClip c, float volume, float pitch)
    {
        if (I == null || c == null) return;
        float now = Time.unscaledTime;
        if (now - I.lastRockTime < 0.25f) return;
        int ringing = 0;
        if (I.voices != null) foreach (var v in I.voices) if (v.isPlaying && v.clip != null && I.IsRock(v.clip)) ringing++;
        if (ringing >= 3) return;
        I.lastRockTime = now;
        if (now < I.rockDuckUntil) volume *= 0.35f;
        Play(c, volume, pitch);
    }

    bool IsRock(AudioClip c)
    {
        if (asteroidExplosions == null) return false;
        foreach (var a in asteroidExplosions) if (a == c) return true;
        return false;
    }

    public static void DuckRocks(float seconds) { if (I) I.rockDuckUntil = Time.unscaledTime + seconds; }

    public static void Click() { if (I) Play(I.click, 0.8f); }
    public static void Hover() { if (I) Play(I.hover, 0.6f); }
}
