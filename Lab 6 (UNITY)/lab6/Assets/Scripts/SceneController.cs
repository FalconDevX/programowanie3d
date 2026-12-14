using UnityEngine;
using UnityEngine.SceneManagement;

// Scene transitions (indices as in File > Build Profiles):
// 0 - Menu, 1 - Game, 2 - Instructions, 3 - GameOver
public class SceneController : MonoBehaviour
{
    // Start the game from the highest unlocked level
    public void StartGame()
    {
        GameState.level = Levels.Progress - 1;   // real progress, not the "unlock all" setting
        GameState.tutorial = false;
        SceneManager.LoadScene(1);
    }

    // flight school with the hologram instructor
    public void StartTraining()
    {
        GameState.tutorial = true;
        SceneManager.LoadScene(1);
    }

    // Play again (game over screen)
    public void Restart()
    {
        if (GameState.victory) GameState.level = 0;
        SceneManager.LoadScene(1);
    }

    public void PlayLevel(int level)
    {
        GameState.level = level;
        GameState.tutorial = false;
        SceneManager.LoadScene(1);
    }

    public void Quit()
    {
        Application.Quit();
#if UNITY_EDITOR
        // Application.Quit does nothing in the editor - stop Play mode instead
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }

    public void GoToInstructions()
    {
        SceneManager.LoadScene(2);
    }

    public void GoToMenu()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(0);
    }

    public void GoToGameOver()
    {
        SceneManager.LoadScene(3);
    }
}
