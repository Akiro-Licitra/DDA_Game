using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Player health: a row of outlined pips in the top-left, one per HP.
///  - Mint/white-ish colours so it stays readable on a red map (no red).
///  - A lost pip flashes white and pops; the row gives a short shake.
///  - At low HP the remaining pips pulse.
/// Added automatically by HudBootstrap if you don't place it yourself. Builds its own canvas.
/// </summary>
public class HealthUI : MonoBehaviour
{
    public PlayerHealth health;

    [Header("Layout")]
    public float pipSize  = 30f;
    public float border   = 3f;
    public float spacing  = 8f;
    public float padding  = 24f;
    public bool  showLabel = true;

    [Header("Colours")]
    public Color fullColor   = new Color(0.30f, 1f, 0.75f, 1f);
    public Color emptyColor  = new Color(0.12f, 0.12f, 0.12f, 0.85f);
    public Color borderColor = new Color(0f, 0f, 0f, 0.9f);
    public Color flashColor  = Color.white;

    [Header("Low health")]
    public int lowHpThreshold = 2;

    private RectTransform   row;
    private RectTransform[] pipRoots;
    private Image[]         fills;
    private int             lastHp;
    private Vector2         rowHome;

    void Start()
    {
        if (health == null) health = FindFirstObjectByType<PlayerHealth>();
        if (health == null)
        {
            Debug.LogError("HealthUI: No PlayerHealth found in the scene!");
            enabled = false;
            return;
        }

        var canvasGO = new GameObject("HealthCanvas", typeof(Canvas), typeof(CanvasScaler));
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight  = 0.5f;

        var rowGO = new GameObject("HealthRow", typeof(RectTransform));
        rowGO.transform.SetParent(canvasGO.transform, false);
        row = rowGO.GetComponent<RectTransform>();
        row.anchorMin = row.anchorMax = row.pivot = new Vector2(0f, 1f);
        rowHome = new Vector2(padding, -padding);
        row.anchoredPosition = rowHome;

        float x = 0f;
        if (showLabel)
        {
            var lblGO = new GameObject("Label", typeof(RectTransform), typeof(Text));
            lblGO.transform.SetParent(row, false);
            var lrt = lblGO.GetComponent<RectTransform>();
            lrt.anchorMin = lrt.anchorMax = lrt.pivot = new Vector2(0f, 1f);
            lrt.sizeDelta = new Vector2(46f, pipSize + border * 2f);
            lrt.anchoredPosition = Vector2.zero;
            var t = lblGO.GetComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.text = "HP";
            t.fontSize = 24;
            t.fontStyle = FontStyle.Bold;
            t.alignment = TextAnchor.MiddleLeft;
            t.color = Color.white;
            t.raycastTarget = false;
            lblGO.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.9f);
            x = 52f;
        }

        int count = health.maxHP;
        pipRoots = new RectTransform[count];
        fills    = new Image[count];
        float full = pipSize + border * 2f;

        for (int i = 0; i < count; i++)
        {
            // Pip root (scales for the "pop"), holding border + fill
            var root = new GameObject($"HP_{i}", typeof(RectTransform), typeof(Image));
            root.transform.SetParent(row, false);
            var rt = root.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(full, full);
            rt.anchoredPosition = new Vector2(x + full * 0.5f + i * (full + spacing), -full * 0.5f);
            var bd = root.GetComponent<Image>();
            bd.color = borderColor;
            bd.raycastTarget = false;
            pipRoots[i] = rt;

            var fillGO = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fillGO.transform.SetParent(root.transform, false);
            var frt = fillGO.GetComponent<RectTransform>();
            frt.anchorMin = Vector2.zero; frt.anchorMax = Vector2.one;
            frt.offsetMin = new Vector2(border, border);
            frt.offsetMax = new Vector2(-border, -border);
            fills[i] = fillGO.GetComponent<Image>();
            fills[i].raycastTarget = false;
        }

        lastHp = health.CurrentHP;
        health.OnHealthChanged += Refresh;
        Refresh(health.CurrentHP, health.maxHP);
    }

    void OnDestroy()
    {
        if (health != null) health.OnHealthChanged -= Refresh;
    }

    void Update()
    {
        if (fills == null || health == null) return;

        // Pulse the remaining pips when HP is low
        if (health.CurrentHP > 0 && health.CurrentHP <= lowHpThreshold)
        {
            float pulse = (Mathf.Sin(Time.unscaledTime * 7f) + 1f) * 0.5f;
            Color c = Color.Lerp(fullColor, Color.white, pulse * 0.65f);
            for (int i = 0; i < health.CurrentHP && i < fills.Length; i++)
                fills[i].color = c;
        }
    }

    private void Refresh(int current, int max)
    {
        for (int i = 0; i < fills.Length; i++)
            fills[i].color = i < current ? fullColor : emptyColor;

        if (current < lastHp)
        {
            for (int i = current; i < lastHp && i < pipRoots.Length; i++)
                StartCoroutine(Punch(i));
            StartCoroutine(Shake());
        }
        else if (current > lastHp)
        {
            for (int i = lastHp; i < current && i < pipRoots.Length; i++)
                StartCoroutine(HealPop(i));
        }
        lastHp = current;
    }

    private IEnumerator Punch(int i)
    {
        const float dur = 0.35f;
        for (float t = 0f; t < dur; t += Time.unscaledDeltaTime)
        {
            float k = t / dur;
            pipRoots[i].localScale = Vector3.one * Mathf.Lerp(1.5f, 1f, k);
            fills[i].color = Color.Lerp(flashColor, emptyColor, k);
            yield return null;
        }
        pipRoots[i].localScale = Vector3.one;
        fills[i].color = emptyColor;
    }

    private IEnumerator HealPop(int i)
    {
        const float dur = 0.45f;
        for (float t = 0f; t < dur; t += Time.unscaledDeltaTime)
        {
            float k = t / dur;
            pipRoots[i].localScale = Vector3.one * Mathf.Lerp(1.6f, 1f, k);
            fills[i].color = Color.Lerp(Color.white, fullColor, k);
            yield return null;
        }
        pipRoots[i].localScale = Vector3.one;
        fills[i].color = fullColor;
    }

    private IEnumerator Shake()
    {
        const float dur = 0.25f;
        for (float t = 0f; t < dur; t += Time.unscaledDeltaTime)
        {
            float k = 1f - t / dur;
            row.anchoredPosition = rowHome + Random.insideUnitCircle * 7f * k;
            yield return null;
        }
        row.anchoredPosition = rowHome;
    }
}