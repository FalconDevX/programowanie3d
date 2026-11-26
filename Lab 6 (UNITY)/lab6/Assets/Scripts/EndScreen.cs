using UnityEngine;
using UnityEngine.UI;

// Game over screen - shows the result of the last flight.
public class EndScreen : MonoBehaviour
{
    public Text title, subtitle, stats, restartLabel;

    void Start()
    {
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        var lvl = Levels.All[Mathf.Clamp(GameState.level, 0, Levels.All.Length - 1)];
        if (GameState.victory)
        {
            title.text = "VICTORY";
            title.color = Color.white;
            subtitle.text = "You made it through the entire asteroid belt.";
            restartLabel.text = "PLAY FROM THE START";
        }
        else
        {
            title.text = "GAME OVER";
            title.color = new Color(0.9f, 0.9f, 0.92f);
            subtitle.text = $"Starfighter destroyed  ·  level {GameState.level + 1}: {lvl.name}";
            restartLabel.text = "TRY AGAIN";
        }
        stats.text =
            $"SCORE   <b>{GameState.score}</b>{(GameState.newRecord ? "   <color=#FFFFFF>NEW RECORD!</color>" : "")}\n" +
            $"LEVEL BEST   <b>{Levels.Best(GameState.level)}</b>\n" +
            $"TARGETS DESTROYED   <b>{GameState.kills}</b>";
    }
}
