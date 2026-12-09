using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

/// <summary>
/// Drop on any object in the scene (e.g. GameManager). Builds its own canvas — no UI setup needed.
/// When PlayerHealth.OnDeath fires: freezes the game, unlocks the cursor, shows stats + Restart/Quit.
/// </summary>
public class GameOverUI : MonoBehaviour
{
    /// <summary>Incremented by TargetHitCounter when an enemy dies.</summary>
    public static int EnemiesDefeated = 0;

    public PlayerHealth playerHealth;

    private GameObject root;
    private Text       statsText;
    private Font       font;
    private float      survived = 0f;
    private bool       gameOver = false;

    void Awake()
    {
        Time.timeScale  = 1f;
        EnemiesDefeated = 0;

        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        if (playerHealth == null)
            playerHealth = FindFirstObjectByType<PlayerHealth>();

        EnsureEventSystem();
        BuildUI();
    }

    void Start()
    {
        if (playerHealth == null)
        {
            Debug.LogError("GameOverUI: No PlayerHealth found in the scene!");
            return;
        }
        playerHealth.OnDeath += HandleDeath;
    }

    void Update()
    {
        if (!gameOver) survived += Time.deltaTime;
    }

    void OnDestroy()
    {
        if (playerHealth != null) playerHealth.OnDeath -= HandleDeath;
    }

    // -------------------------------------------------------------------------
    private void HandleDeath()
    {
        if (gameOver) return;
        gameOver = true;

        int mins = (int)(survived / 60f);
        int secs = (int)(survived % 60f);
        statsText.text = $"Survived: {mins}:{secs:00}\nEnemies defeated: {EnemiesDefeated}";
        root.SetActive(true);

        // Stop player input (mouse clicks still register at timeScale 0)
        DisableIfFound<PlayerShooter>();
        DisableIfFound<FirstPersonMovement>();
        DisableIfFound<FirstPersonLook>();

        Time.timeScale   = 0f;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible   = true;
    }

    private void DisableIfFound<T>() where T : Behaviour
    {
        var c = FindFirstObjectByType<T>();
        if (c != null) c.enabled = false;
    }

    private void Restart()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    private void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // -------------------------------------------------------------------------
    // UI construction
    // -------------------------------------------------------------------------
    private void EnsureEventSystem()
    {
        if (FindFirstObjectByType<EventSystem>() != null) return;
        new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    private void BuildUI()
    {
        var canvasGO = new GameObject("GameOverCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight  = 0.5f;

        root = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        root.transform.SetParent(canvasGO.transform, false);
        var rt = root.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        root.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.78f);

        MakeText(root.transform, "GAME OVER", 110, new Vector2(0, 230), new Color(0.95f, 0.15f, 0.15f, 1f));
        statsText = MakeText(root.transform, "", 44, new Vector2(0, 60), Color.white);
        MakeButton(root.transform, "Restart", new Vector2(-190, -130), Restart);
        MakeButton(root.transform, "Quit",    new Vector2( 190, -130), Quit);

        root.SetActive(false);
    }

    private Text MakeText(Transform parent, string content, int size, Vector2 pos, Color color)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(1200f, size * 3f);
        rt.anchoredPosition = pos;

        var t = go.GetComponent<Text>();
        t.font      = font;
        t.text      = content;
        t.fontSize  = size;
        t.color     = color;
        t.alignment = TextAnchor.MiddleCenter;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow   = VerticalWrapMode.Overflow;
        t.raycastTarget      = false;
        return t;
    }

    private void MakeButton(Transform parent, string label, Vector2 pos, UnityEngine.Events.UnityAction onClick)
    {
        var go = new GameObject(label + "Button", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(320f, 90f);
        rt.anchoredPosition = pos;

        var img = go.GetComponent<Image>();
        img.color = new Color(0.2f, 0.2f, 0.2f, 1f);

        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(onClick);

        MakeText(go.transform, label, 40, Vector2.zero, Color.white);
    }
}
