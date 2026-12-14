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
        // the gold centred title (with the emblem) is final as built - the older logo effect only for the old layout
        var block = transform.Find("Title Block");
        if (block != null && block.Find("Emblem") == null) EmphasiseTitle();
        // the first entry starts selected (gold frame), like a console menu
        var es = UnityEngine.EventSystems.EventSystem.current;
        if (es != null && es.firstSelectedGameObject != null) es.SetSelectedGameObject(es.firstSelectedGameObject);
    }

    // Logo-style title: "X-WING" in a big spaced metallic face with a light sweep, an engine-glow accent line
    // and "RUNNER" widely tracked in engine orange underneath; slides in when the menu opens.
    void EmphasiseTitle()
    {
        var block = transform.Find("Title Block") as RectTransform;
        var title = block != null ? block.Find("Title")?.GetComponent<Text>() : null;
        if (title == null) return;
        var bold = Resources.Load<Font>("Fonts/Rajdhani-Bold");
        Material glow = title.material;

        // dark band behind the logo so it reads on any background
        var shade = GameObject.Find("Shade")?.GetComponent<Image>();
        var band = new GameObject("Title Backdrop", typeof(RectTransform)).AddComponent<Image>();
        band.rectTransform.SetParent(block, false);
        TopLeft(band.rectTransform, new Vector2(-110f, 40f), new Vector2(1500f, 320f));
        band.sprite = shade != null ? shade.sprite : null;
        band.color = new Color(0f, 0f, 0.02f, 0.75f);
        band.raycastTarget = false;

        // main word
        title.text = "X-WING";
        if (bold) title.font = bold;
        title.fontSize = 128;
        title.fontStyle = FontStyle.Normal;
        title.alignment = TextAnchor.UpperLeft;
        title.color = Color.white;
        title.transform.SetAsLastSibling();
        TopLeft(title.rectTransform, Vector2.zero, new Vector2(1100f, 140f));
        foreach (var sh in title.GetComponents<Shadow>()) DestroyImmediate(sh);
        var fx = title.gameObject.AddComponent<TitleEffect>();
        fx.spacing = 22f;
        var drop = title.gameObject.AddComponent<Shadow>();
        drop.effectColor = new Color(0f, 0f, 0f, 0.75f);
        drop.effectDistance = new Vector2(5f, -6f);

        // engine-glow accent line: bright core on the left fading to the right
        var line = new GameObject("Accent Line", typeof(RectTransform)).AddComponent<Image>();
        line.rectTransform.SetParent(block, false);
        TopLeft(line.rectTransform, new Vector2(6f, -140f), new Vector2(600f, 3f));
        line.sprite = shade != null ? shade.sprite : null;
        line.color = new Color(1f, 0.5f, 0.22f, 1f);
        line.material = glow;
        line.raycastTarget = false;
        var core = new GameObject("Accent Core", typeof(RectTransform)).AddComponent<Image>();
        core.rectTransform.SetParent(block, false);
        TopLeft(core.rectTransform, new Vector2(6f, -139f), new Vector2(110f, 5f));
        core.color = new Color(1f, 0.85f, 0.6f, 1f);
        core.material = glow;
        core.raycastTarget = false;

        // sub word
        var sub = new GameObject("Subtitle", typeof(RectTransform)).AddComponent<Text>();
        sub.rectTransform.SetParent(block, false);
        TopLeft(sub.rectTransform, new Vector2(8f, -150f), new Vector2(1000f, 60f));
        sub.font = bold ? bold : title.font;
        sub.fontSize = 46;
        sub.text = "RUNNER";
        sub.alignment = TextAnchor.UpperLeft;
        sub.horizontalOverflow = HorizontalWrapMode.Overflow;
        sub.material = glow;
        sub.raycastTarget = false;
        var sfx = sub.gameObject.AddComponent<TitleEffect>();
        sfx.spacing = 36f;
        sfx.top = new Color(1f, 0.78f, 0.5f);
        sfx.bottom = new Color(1f, 0.42f, 0.16f);
        sfx.shineEvery = 0f;
        var sdrop = sub.gameObject.AddComponent<Shadow>();
        sdrop.effectColor = new Color(0f, 0f, 0f, 0.7f);
        sdrop.effectDistance = new Vector2(3f, -4f);

        StartCoroutine(TitleIntro(block));

        // the button column was laid out 280 px right of the title - line its left edge up with the logo
        var items = transform.Find("Menu Items") as RectTransform;
        if (items != null) items.anchoredPosition += new Vector2(-items.sizeDelta.x * 0.5f, -70f);   // and below "RUNNER"
    }

    static void TopLeft(RectTransform rt, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    IEnumerator TitleIntro(RectTransform block)
    {
        // Unity objects can't use ?? (a missing component is a "fake null"), so check explicitly
        var cg = block.GetComponent<CanvasGroup>();
        if (cg == null) cg = block.gameObject.AddComponent<CanvasGroup>();
        cg.blocksRaycasts = false;
        Vector2 rest = block.anchoredPosition;
        for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / 0.9f)
        {
            float k = 1f - Mathf.Pow(1f - t, 3f);
            cg.alpha = k;
            block.anchoredPosition = rest + new Vector2(-70f * (1f - k), 0f);
            yield return null;
        }
        cg.alpha = 1f;
        block.anchoredPosition = rest;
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
            float best = Levels.BestTime(i);
            bestScores[i].text = ok ? (best > 0f ? $"BEST  {Levels.FormatTime(best)}" : "NO RECORD YET") : "LOCKED";
        }
        if (playLabel) playLabel.text = Levels.Progress > 1 ? "CONTINUE" : "PLAY";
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
