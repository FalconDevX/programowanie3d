using UnityEngine;

// Plays sound effects and music. A single instance survives scene changes, so the music never stops.
public class SoundManager : MonoBehaviour
{
    public static SoundManager I { get; private set; }

    public AudioClip music, laser, torpedo, explosion, hit, click, hover, pickup, levelComplete, countdown, go, flyby;

    AudioSource musicSource;
    AudioSource sfxSource;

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
        sfxSource = gameObject.AddComponent<AudioSource>();
        sfxSource.playOnAwake = false;

        Settings.Changed += Refresh;
        Refresh();
        musicSource.Play();
    }

    void OnDestroy()
    {
        if (I == this) Settings.Changed -= Refresh;
    }

    void Refresh()
    {
        if (musicSource != null) musicSource.volume = Settings.MusicVolume * 0.55f;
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
