using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Glowing border around the screen edges while the DDA Shield modifier is active.
///  - Gentle pulse while the shield is up; pulses fast in its last few seconds (about to expire).
///  - When the shield absorbs a hit it flashes white and fades (the "break").
/// Built from stacked edge strips (no sprites needed). Added automatically by HudBootstrap.
/// </summary>
public class ShieldBorderUI : MonoBehaviour
{
    public Color shieldColor    = new Color(0.35f, 0.85f, 1f, 1f);   // cyan: distinct from the red map
    [Tooltip("How far the glow reaches in from each edge (reference pixels)")]
    public float edgeSize       = 64f;
    [Range(2, 8)] public int layers = 4;
    [Range(0.05f, 0.6f)] public float layerAlpha = 0.28f;
    [Tooltip("Seconds left at which the border starts pulsing fast")]
    public float lowTimeWarning = 3f;

    private Canvas  canvas;
    private Image[] strips;
    private float   displayAlpha;
    private float   flash;

    void Awake()
    {
        var canvasGO = new GameObject("ShieldCanvas", typeof(Canvas), typeof(CanvasScaler));
        canvasGO.transform.SetParent(transform, false);
        canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 45;   // under the other HUD pieces
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight  = 0.5f;

        strips = new Image[layers * 4];
        for (int i = 0; i < layers; i++)
        {
            float th = edgeSize * (i + 1) / layers;
            strips[i * 4 + 0] = MakeStrip(canvasGO.transform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1f), new Vector2(0, th)); // top
            strips[i * 4 + 1] = MakeStrip(canvasGO.transform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0f), new Vector2(0, th)); // bottom
            strips[i * 4 + 2] = MakeStrip(canvasGO.transform, new Vector2(0, 0), new Vector2(0, 1), new Vector2(0f, 0.5f), new Vector2(th, 0)); // left
            strips[i * 4 + 3] = MakeStrip(canvasGO.transform, new Vector2(1, 0), new Vector2(1, 1), new Vector2(1f, 0.5f), new Vector2(th, 0)); // right
        }
        canvas.enabled = false;
    }

    private static Image MakeStrip(Transform parent, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 size)
    {
        var go = new GameObject("Edge", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = aMin; rt.anchorMax = aMax; rt.pivot = pivot;
        rt.sizeDelta = size;
        rt.anchoredPosition = Vector2.zero;
        var img = go.GetComponent<Image>();
        img.raycastTarget = false;
        img.color = Color.clear;
        return img;
    }

    void OnEnable()  { EEGStressManager.OnShieldBlocked += HandleBlocked; }
    void OnDisable() { EEGStressManager.OnShieldBlocked -= HandleBlocked; }

    private void HandleBlocked() { flash = 1f; }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        var   m  = EEGStressManager.Instance;
        bool  active = m != null && m.ShieldActive;

        float target = 0f;
        if (active)
        {
            bool lowTime = m.ActiveModifier == EEGStressManager.DdaModifier.Shield
                           && m.ModifierTimeRemaining <= lowTimeWarning;
            if (lowTime)
            {
                float fast = (Mathf.Sin(Time.unscaledTime * 14f) + 1f) * 0.5f;
                target = 0.25f + 0.75f * fast;
            }
            else
            {
                target = 0.75f + 0.25f * (Mathf.Sin(Time.unscaledTime * 3f) + 1f) * 0.5f;
            }
        }

        displayAlpha = Mathf.MoveTowards(displayAlpha, target, dt * (active ? 5f : 3f));
        flash        = Mathf.MoveTowards(flash, 0f, dt * 3f);

        float a = Mathf.Clamp01(displayAlpha + flash);
        canvas.enabled = a > 0.002f;
        if (!canvas.enabled) return;

        Color c = Color.Lerp(shieldColor, Color.white, flash);
        c.a = layerAlpha * a;
        for (int i = 0; i < strips.Length; i++) strips[i].color = c;
    }
}