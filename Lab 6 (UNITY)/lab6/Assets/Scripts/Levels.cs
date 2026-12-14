using UnityEngine;

// Level definition.
public class LevelDefinition
{
    public string name;
    public string description;
    public float length;          // route length [m]
    public float speed;           // player ship speed [m/s]
    public float density;         // asteroids per 100 m of route
    public float minRadius, maxRadius;
    public float enemyInterval;   // seconds between enemy fighters (0 = none)
    public float enemySpeed;      // enemies' own speed [m/s]
    public int sky;               // skybox material index
    public float skyRotation;
    public Color sunColor;
    public int planet;            // background planet (0 forest, 1 gas giant, 2 desert, 3 ice, 4 lava, 5 city)
    public Vector3 planetOffset;  // planet position relative to the camera
    public float planetScale = 1f;
    public bool shattered;        // the planet is broken open: glowing core, chunks and debris flying off it
    public bool destroyers;       // an Imperial fleet (Star Destroyers) cruises alongside the route

    // look of the level (alpha 0 / zero vector = the default teal back-lit field, see Atmosphere)
    public Color haze;            // fog / sky haze colour
    public Color light;           // sun light colour
    public Vector3 sunDir;        // direction towards the sun
    public float fog;             // fog density (0 = default)
}

public static class Levels
{
    public static readonly LevelDefinition[] All =
    {
        new LevelDefinition { name = "LAUNCH ORBIT", description = "A sparse field to warm up.",
            length = 2520, speed = 57, density = 8, minRadius = 0.8f, maxRadius = 2.2f, sky = 0, skyRotation = 0,
            sunColor = new Color(1f, 0.93f, 0.78f), planet = 0, planetOffset = new Vector3(-750f, -220f, 1500f) },
        // golden belt: a low star on the left shining through dust, a night-side city world on the right
        new LevelDefinition { name = "ASTEROID BELT", description = "Denser, faster and bigger rocks.",
            length = 3420, speed = 69, density = 15, minRadius = 0.8f, maxRadius = 3.6f, sky = 1, skyRotation = 90,
            sunColor = new Color(1f, 0.8f, 0.52f), planet = 5, planetOffset = new Vector3(900f, 170f, 1650f), planetScale = 1.35f,
            haze = new Color(0.085f, 0.052f, 0.024f, 1f), light = new Color(1f, 0.74f, 0.44f, 1f),
            sunDir = new Vector3(-0.85f, 0.1f, 1f), fog = 0.0019f },
        new LevelDefinition { name = "PATROL", description = "The first enemy fighters on your course.",
            length = 3960, speed = 75, density = 9, minRadius = 0.8f, maxRadius = 3f, enemyInterval = 2.6f, enemySpeed = 63,
            sky = 2, skyRotation = 30, sunColor = new Color(1f, 0.62f, 0.34f), planet = 2, planetOffset = new Vector3(-650f, 300f, 1550f) },
        new LevelDefinition { name = "SQUADRON", description = "Whole enemy flights and dense rocks.",
            length = 4680, speed = 87, density = 11, minRadius = 0.8f, maxRadius = 3.6f, enemyInterval = 1.7f, enemySpeed = 77,
            sky = 0, skyRotation = 200, sunColor = new Color(0.58f, 0.74f, 1f), planet = 3, planetOffset = new Vector3(700f, -260f, 1500f),
            destroyers = true, fog = 0.0006f },
        new LevelDefinition { name = "BELT CORE", description = "Finale: everything at once, full throttle.",
            length = 5400, speed = 100, density = 16, minRadius = 0.8f, maxRadius = 5f, enemyInterval = 1.25f, enemySpeed = 87,
            sky = 2, skyRotation = 220, sunColor = new Color(1f, 0.42f, 0.28f), planet = 4, planetOffset = new Vector3(-500f, -330f, 1350f) },
        new LevelDefinition { name = "SHATTERED WORLD", description = "Through the debris of a planet torn apart.",
            length = 5760, speed = 98, density = 17, minRadius = 0.6f, maxRadius = 4.2f, enemyInterval = 1.6f, enemySpeed = 84,
            sky = 0, skyRotation = 140, sunColor = new Color(1f, 0.9f, 0.75f), planet = 2,
            planetOffset = new Vector3(390f, -70f, 640f), planetScale = 0.5f, shattered = true,
            // smoky, ash-filled space around the dying world: thicker, warmer haze
            haze = new Color(0.075f, 0.045f, 0.024f, 1f), light = new Color(1f, 0.8f, 0.58f, 1f),
            sunDir = new Vector3(-0.62f, 0.14f, 1f), fog = 0.0017f },
    };

    // flight school (menu > TRAINING): an empty sector - the tutorial puts every rock, crystal and fighter
    // in front of the player itself, one step at a time
    public static readonly LevelDefinition Training = new LevelDefinition
    {
        name = "TRAINING", description = "Flight school with Lt. Nara Voss.",
        length = 100000, speed = 30, density = 0, minRadius = 1f, maxRadius = 3f, enemySpeed = 30,
        sky = 0, skyRotation = 60, sunColor = new Color(1f, 0.95f, 0.88f), planet = 3, planetOffset = new Vector3(700f, -200f, 1500f),
    };

    // levels earned by playing (the save) - the "Unlock all levels" setting doesn't touch it
    public static int Progress => Mathf.Clamp(PlayerPrefs.GetInt("unlocked", 1), 1, All.Length);

    // levels that can be picked in the menu
    public static int Unlocked
    {
        get => Settings.UnlockAll ? All.Length : Progress;
        set { if (value > Progress) { PlayerPrefs.SetInt("unlocked", Mathf.Min(value, All.Length)); PlayerPrefs.Save(); } }
    }

    public static int Best(int level) => PlayerPrefs.GetInt("best_" + level, 0);

    // best race time from A to B in seconds (0 = none yet)
    public static float BestTime(int level) => PlayerPrefs.GetFloat("besttime_" + level, 0f);

    public static bool SaveBestTime(int level, float time)
    {
        float b = BestTime(level);
        if (b > 0f && time >= b) return false;
        PlayerPrefs.SetFloat("besttime_" + level, time);
        PlayerPrefs.Save();
        return true;
    }

    public static string FormatTime(float t) => $"{(int)(t / 60f):00}:{t % 60f:00.00}";

    public static bool SaveBest(int level, int score)
    {
        if (score <= Best(level)) return false;
        PlayerPrefs.SetInt("best_" + level, score);
        PlayerPrefs.Save();
        return true;
    }
}

// State passed between scenes
public static class GameState
{
    public static int level;          // index 0..5
    public static bool tutorial;      // flying the training mission instead of a level
    public static int score;
    public static int kills;
    public static float time;         // race time of the last flight (0 = not finished)
    public static bool victory;       // the last level was completed
    public static bool newRecord;
}
