using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Small message at the top of the screen whenever a new difficulty modifier starts
/// (e.g. "Stamina consumption decreased!").
///   Buffs (the game got easier)  -> mint
///   Nerfs (the game got harder)  -> violet      (deliberately not red: the map is red)
/// A coloured bar on the left of the message backs up the colour. The wording is identical
/// whichever DDA method is running. Added automatically by HudBootstrap; builds its own canvas.
/// </summary>
public class ModifierToastUI : MonoBehaviour
{
    public bool showMessages = true;

    [Header("Colours")]
    public Color buffColor = new Color(0.30f, 1f, 0.75f, 1f);
    public Color nerfColor = new Color(0.78f, 0.48f, 1f, 1f);

    [Header("Layout / timing")]
    public float topOffset   = 170f;    // below the objective text
    public float fadeIn      = 0.2f;
    public float hold        = 2.8f;
    public float fadeOut     = 0.7f;

    public static ModifierToastUI Instance { get; private set; }

    private CanvasGroup   group;
    private RectTransform pill;
    private Text          label;
    private Image         accent;
    private Coroutine     running;

    void Awake()
    {
        Instance = this;
        var canvasGO = new GameObject("ModifierToastCanvas", typeof(Canvas), typeof(CanvasScaler));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 55;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight  = 0.5f;

        var pillGO = new GameObject("Toast", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
        pillGO.transform.SetParent(canvasGO.transform, false);
        pill = pillGO.GetComponent<RectTransform>();
        pill.anchorMin = pill.anchorMax = pill.pivot = new Vector2(0.5f, 1f);
        pill.sizeDelta = new Vector2(620f, 56f);
        pill.anchoredPosition = new Vector2(0f, -topOffset);
        var bg = pillGO.GetComponent<Image>();
        bg.color = new Color(0f, 0f, 0f, 0.65f);
        bg.raycastTarget = false;
        group = pillGO.GetComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;
        group.interactable   = false;

        var accGO = new GameObject("Accent", typeof(RectTransform), typeof(Image));
        accGO.transform.SetParent(pill, false);
        var art = accGO.GetComponent<RectTransform>();
        art.anchorMin = new Vector2(0f, 0f);
        art.anchorMax = new Vector2(0f, 1f);
        art.pivot     = new Vector2(0f, 0.5f);
        art.sizeDelta = new Vector2(8f, 0f);
        art.anchoredPosition = Vector2.zero;
        accent = accGO.GetComponent<Image>();
        accent.raycastTarget = false;

        var txtGO = new GameObject("Text", typeof(RectTransform), typeof(Text));
        txtGO.transform.SetParent(pill, false);
        var trt = txtGO.GetComponent<RectTransform>();
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(20f, 0f); trt.offsetMax = new Vector2(-12f, 0f);
        label = txtGO.GetComponent<Text>();
        label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.fontSize = 30;
        label.fontStyle = FontStyle.Bold;
        label.alignment = TextAnchor.MiddleCenter;
        label.raycastTarget = false;
        txtGO.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void OnEnable()  { EEGStressManager.OnModifierStarted += Show; }
    void OnDisable() { EEGStressManager.OnModifierStarted -= Show; }

    private void Show(EEGStressManager.DdaModifier mod, bool harder)
    {
        Display(MessageFor(mod), !harder);
    }

    /// <summary>Show any message in the same style (buff = mint, nerf = violet). Safe to call if no HUD exists.</summary>
    public static void Post(string text, bool buff)
    {
        if (Instance != null) Instance.Display(text, buff);
    }

    private void Display(string text, bool buff)
    {
        if (!showMessages || string.IsNullOrEmpty(text)) return;

        Color c = buff ? buffColor : nerfColor;
        label.text   = text;
        label.color  = c;
        accent.color = c;

        if (running != null) StopCoroutine(running);
        running = StartCoroutine(Play());
    }

    private static string MessageFor(EEGStressManager.DdaModifier mod)
    {
        switch (mod)
        {
            case EEGStressManager.DdaModifier.StaminaDrain:    return "Stamina consumption increased!";
            case EEGStressManager.DdaModifier.RapidFire:       return "Enemies are shooting faster!";
            case EEGStressManager.DdaModifier.FastProjectile:  return "Enemy bullets are faster!";
            case EEGStressManager.DdaModifier.StaminaBoost:    return "Stamina consumption decreased!";
            case EEGStressManager.DdaModifier.SlowFire:        return "Enemies are shooting slower!";
            case EEGStressManager.DdaModifier.SlowProjectile:  return "Enemy bullets are slower!";
            case EEGStressManager.DdaModifier.Shield:          return "Shield up - blocks the next hit!";
            default:                                           return "";
        }
    }

    private IEnumerator Play()
    {
        for (float t = 0f; t < fadeIn; t += Time.unscaledDeltaTime)
        {
            float k = t / fadeIn;
            group.alpha = k;
            pill.localScale = Vector3.one * Mathf.Lerp(1.12f, 1f, k);
            yield return null;
        }
        group.alpha = 1f;
        pill.localScale = Vector3.one;

        yield return new WaitForSecondsRealtime(hold);

        for (float t = 0f; t < fadeOut; t += Time.unscaledDeltaTime)
        {
            group.alpha = 1f - t / fadeOut;
            yield return null;
        }
        group.alpha = 0f;
        running = null;
    }
}