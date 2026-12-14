using UnityEngine;
using UnityEngine.SceneManagement;

// Command-line options of the built game (handy for testing):
//   -level N           start level N (1-5) straight away, skipping the menu
//   -quality NAME|N    graphics quality: low / medium / high / ultra or 0-3
public static class LaunchOptions
{
    static bool done;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Apply()
    {
        if (done) return;
        done = true;
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            string a = args[i].ToLowerInvariant(), v = args[i + 1].ToLowerInvariant();
            if (a == "-quality")
            {
                int q = System.Array.FindIndex(Settings.QualityNames, n => n.ToLowerInvariant() == v);
                if (q < 0 && int.TryParse(v, out int n)) q = n;
                if (q >= 0) Settings.Quality = q;
            }
            else if (a == "-level" && int.TryParse(v, out int lvl) && SceneManager.GetActiveScene().buildIndex == 0)
            {
                GameState.level = Mathf.Clamp(lvl - 1, 0, Levels.All.Length - 1);
                SceneManager.LoadScene(1);
            }
        }
    }
}
