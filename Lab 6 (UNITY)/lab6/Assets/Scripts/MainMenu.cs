using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Main menu: switches panels (level select, settings) with a fade, level cards.
public class MainMenu : MonoBehaviour
{
    public CanvasGroup[] panels;          // 0 - levels, 1 - settings
    public Button[] levelCards;
    public GameObject[] locks;
    public Text[] bestScores;
    public Text playLabel;                // "PLAY" / "CONTINUE"

    int open = -1;
    Coroutine anim;

    void Start()
    {
        Time.timeScale = 1f;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        foreach (var p in panels) SetPanel(p, 0f, false);
        RefreshCards();
    }

    void Update()
    {
        if (open >= 0 && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            Close();
    }

    public void RefreshCards()
    {
        int unlocked = Levels.Unlocked;
        for (int i = 0; i < levelCards.Length; i++)
        {
            bool ok = i < unlocked;
            levelCards[i].interactable = ok;
            locks[i].SetActive(!ok);
            int best = Levels.Best(i);
            bestScores[i].text = ok ? (best > 0 ? $"BEST  {best}" : "NO RECORD YET") : "LOCKED";
        }
        if (playLabel) playLabel.text = unlocked > 1 ? "CONTINUE" : "PLAY";
    }

    // clicking the button that opened a panel closes it again
    public void TogglePanel(int i)
    {
        if (open == i) Close();
        else Open(i);
    }

    public void Open(int i)
    {
        if (anim != null) StopCoroutine(anim);
        anim = StartCoroutine(Animate(open, i));
        open = i;
        if (i == 0) RefreshCards();
    }

    public void Close()
    {
        if (anim != null) StopCoroutine(anim);
        anim = StartCoroutine(Animate(open, -1));
        open = -1;
    }

    IEnumerator Animate(int from, int to)
    {
        var a = from >= 0 ? panels[from] : null;
        var b = to >= 0 ? panels[to] : null;
        if (b != null) b.gameObject.SetActive(true);
        float t = 0f;
        float aStart = a != null ? a.alpha : 0f;
        while (t < 1f)
        {
            t = Mathf.Min(1f, t + Time.unscaledDeltaTime / 0.22f);
            float e = 1f - (1f - t) * (1f - t);
            if (a != null) SetPanel(a, aStart * (1f - e), false);
            if (b != null) SetPanel(b, e, true);
            yield return null;
        }
        if (a != null) a.gameObject.SetActive(false);
    }

    static void SetPanel(CanvasGroup p, float alpha, bool active)
    {
        p.alpha = alpha;
        p.interactable = active;
        p.blocksRaycasts = active;
        var rt = (RectTransform)p.transform;
        rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, rt.anchoredPosition.y);
        rt.localScale = Vector3.one * Mathf.Lerp(0.97f, 1f, alpha);
        if (!active && alpha <= 0f) p.gameObject.SetActive(false);
    }
}
