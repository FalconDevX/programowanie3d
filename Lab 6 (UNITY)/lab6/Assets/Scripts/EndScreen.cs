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
            subtitle.text = "You raced through every asteroid field.";
            restartLabel.text = "PLAY FROM THE START";
        }
        else
        {
            title.text = "GAME OVER";
            title.color = new Color(0.9f, 0.9f, 0.92f);
            subtitle.text = GameState.tutorial ? "Starfighter destroyed  ·  training" : $"Starfighter destroyed  ·  level {GameState.level + 1}: {lvl.name}";
            restartLabel.text = "TRY AGAIN";
        }
        stats.text =
            (GameState.time > 0f ? $"TIME   <b>{Levels.FormatTime(GameState.time)}</b>{(GameState.newRecord ? "   <color=#FFFFFF>NEW RECORD!</color>" : "")}\n" : "") +
            $"BEST TIME   <b>{(Levels.BestTime(GameState.level) > 0f ? Levels.FormatTime(Levels.BestTime(GameState.level)) : "--:--.--")}</b>\n" +
            $"SCORE   <b>{GameState.score}</b>\n" +
            $"TARGETS DESTROYED   <b>{GameState.kills}</b>";
    }
}
