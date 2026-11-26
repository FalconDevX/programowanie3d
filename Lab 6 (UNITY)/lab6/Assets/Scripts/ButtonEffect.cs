using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Minimalist button hover: the label slides right and brightens to white, thin corner brackets fade in, plus a sound.
public class ButtonEffect : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler, IPointerClickHandler
{
    public Graphic label;            // button text (and optional icon) - recoloured on hover
    public Graphic icon;
    public Graphic brackets;         // corner brackets shown on hover
    public Color normalColor = new Color(0.84f, 0.85f, 0.87f);
    public Color hoverColor = Color.white;
    public Color disabledColor = new Color(0.5f, 0.48f, 0.45f, 0.6f);
    public float slide = 14f;
    public float speed = 14f;

    RectTransform content;
    bool hovered;
    float t;
    Selectable selectable;

    void Awake()
    {
        selectable = GetComponent<Selectable>();
        var c = transform.Find("Content");
        if (c != null) content = (RectTransform)c;
        Apply(0f);
    }

    void OnDisable()
    {
        hovered = false;
        t = 0f;
        Apply(0f);
    }

    bool Interactable => selectable == null || selectable.interactable;

    void Update()
    {
        float target = hovered && Interactable ? 1f : 0f;
        t = Mathf.MoveTowards(t, target, Time.unscaledDeltaTime * speed * 0.4f);
        Apply(Mathf.SmoothStep(0f, 1f, t));
    }

    void Apply(float k)
    {
        Color c = Interactable ? Color.Lerp(normalColor, hoverColor, k) : disabledColor;
        if (label) label.color = c;
        if (icon) icon.color = c;
        if (brackets)
        {
            var b = hoverColor;
            b.a = k * 0.9f;
            brackets.color = b;
            brackets.rectTransform.localScale = Vector3.one * Mathf.Lerp(1.04f, 1f, k);
        }
        if (content) content.anchoredPosition = new Vector2(slide * k, 0f);
    }

    public void OnPointerEnter(PointerEventData e)
    {
        hovered = true;
        if (Interactable) SoundManager.Hover();
    }

    public void OnPointerExit(PointerEventData e) => hovered = false;
    public void OnSelect(BaseEventData e) => hovered = true;
    public void OnDeselect(BaseEventData e) => hovered = false;

    public void OnPointerClick(PointerEventData e)
    {
        if (Interactable) SoundManager.Click();
    }
}
