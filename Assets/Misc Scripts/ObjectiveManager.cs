using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Main objective loop. Drop on an empty GameObject (e.g. GameManager) and fill in the references.
///
///   1. Hold E at the central orb  -> orb disappears, a random unactivated plate's wire lights up
///                                    with a thin yellow stripe (flowing out from the centre).
///   2. Run to that plate, hold E  -> plate activates (an orb appears on it), central orb respawns.
///   3. Repeat until every plate is active, then hold E at the central orb one last time -> YOU WIN.
///
/// Builds its own HUD (objective text, plate counter, hold-E prompt/progress bar, victory panel).
/// Wire stripes are generated at runtime from the wire's own rectangular pieces, so no extra art is needed.
/// </summary>
public class ObjectiveManager : MonoBehaviour
{
    /// <summary>Fired when an outer plate is activated (index into the plates array).</summary>
    public static event System.Action<int> OnPlateActivated;
    /// <summary>Fired when the final central activation completes.</summary>
    public static event System.Action OnWon;

    [System.Serializable]
    public class PlateLink
    {
        [Tooltip("The outer plate the player must reach")]
        public Transform plate;
        [Tooltip("Parent of the rectangular pieces that make up the wire leading to this plate (or a single piece)")]
        public Transform wireRoot;
        [Tooltip("Optional: more wire pieces or parents (cubes that aren't under Wire Root). Drag several in at once onto this field")]
        public Transform[] extraWirePieces;

        [Tooltip("Optional: exact spot for this plate's activated orb. Use it if automatic placement looks off")]
        public Transform orbAnchor;
        [Tooltip("Flip which side of the plate the orb sits on (for plates mounted on a wall)")]
        public bool flipOrbSide;

        [HideInInspector] public List<GameObject> stripes = new List<GameObject>();
        [HideInInspector] public List<float> stripeEnds = new List<float>();   // cumulative 0-1 along the wire
        [HideInInspector] public float revealSeconds;
        [HideInInspector] public bool activated;
    }

    [Header("Scene references")]
    public GameObject  centerOrb;
    public Transform   centerPlate;
    public PlateLink[] plates;
    [Tooltip("Optional. Found by the 'Player' tag if empty")]
    public Transform   player;

    [Header("Interaction")]
    public KeyCode interactKey  = KeyCode.E;
    [Tooltip("Seconds the key must be held")]
    public float   holdSeconds  = 2f;
    [Tooltip("Max horizontal distance from the orb")]
    public float   orbRange     = 3.5f;
    [Tooltip("Max horizontal distance from a plate's centre")]
    public float   plateRange   = 4f;

    [Header("Wire stripe")]
    [Tooltip("Optional. Leave empty for an auto-made unlit yellow material")]
    public Material stripeMaterial;
    [Range(0.05f, 0.6f)]
    public float stripeWidthFraction = 0.2f;   // fraction of the wire's width
    [Tooltip("How far (metres) the stripe sits above the wire surface. Raise it if you see flicker")]
    public float stripeHeightOffset  = 0.02f;
    [Tooltip("Metres per second the stripe travels from the centre out to the plate")]
    public float wireRevealSpeed     = 15f;
    public Color stripeColor = new Color(1f, 0.85f, 0.1f, 1f);

    [Header("Rewards")]
    [Tooltip("Heal when this many plates have been activated (in activation order). 2 and 4 = the 2nd and 4th plate")]
    public int[] healAtPlateCount = { 2, 4 };
    public int   healAmount       = 2;

    [Header("Activated orbs")]
    [Tooltip("Extra distance (metres) to push the orbs on outer plates away from their surface")]
    public float orbSurfaceNudge = 0f;

    // -------------------------------------------------------------------------
    private enum Phase { WaitingForOrb, FollowingWire, Won }

    private Phase       phase;
    private int         activatedCount;
    private int         currentIndex = -1;
    private List<int>   order = new List<int>();
    private float       progress;
    private Vector3     orbScale;
    private Vector3     roomCenter;       // centre of the central plate
    private float       orbSurfaceGap;    // orb centre height above the central plate's surface
    private Material    runtimeStripeMat;
    private PlayerHealth playerHealth;

    // UI
    private Font       font;
    private Text       objectiveText, counterText, promptText, statsText;
    private RectTransform barFill;
    private GameObject barRoot, victoryRoot;

    public int  ActivatedPlates => activatedCount;
    public bool HasWon          => phase == Phase.Won;

    // =========================================================================
    void Awake()
    {
        Time.timeScale = 1f;
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }

    void Start()
    {
        if (player == null)
        {
            var go = GameObject.FindGameObjectWithTag("Player");
            if (go != null) player = go.transform;
        }

        if (centerOrb == null || plates == null || plates.Length == 0)
        {
            Debug.LogError("ObjectiveManager: assign Center Orb and at least one plate!");
            enabled = false;
            return;
        }
        if (player == null) Debug.LogError("ObjectiveManager: no Player found (tag 'Player')!");

        orbScale  = centerOrb.transform.localScale;

        // How high above its plate's surface does the orb float? (measured along the plate's own normal)
        if (centerPlate != null)
        {
            PlateFrame cf = GetPlateFrame(centerPlate);
            Vector3 toOrb = centerOrb.transform.position - cf.center;
            if (Vector3.Dot(cf.normal, toOrb) < 0f) cf.normal = -cf.normal;   // the orb is on the visible side
            roomCenter    = cf.center;
            orbSurfaceGap = Vector3.Dot(toOrb, cf.normal) - cf.halfThickness;
        }
        else
        {
            roomCenter    = centerOrb.transform.position;
            orbSurfaceGap = 0.5f;
        }

        BuildStripes();

        // Random order in which wires get revealed
        for (int i = 0; i < plates.Length; i++) order.Add(i);
        for (int i = order.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }

        EnsureEventSystem();
        BuildUI();

        centerOrb.SetActive(true);
        SetPhase(Phase.WaitingForOrb);
    }

    // =========================================================================
    // Per-frame interaction
    // =========================================================================
    void Update()
    {
        if (phase == Phase.Won || Time.timeScale == 0f || player == null) return;

        Transform target = CurrentTarget();
        float     range  = (phase == Phase.WaitingForOrb) ? orbRange : plateRange;

        bool inRange = target != null && HorizontalDistance(player.position, target.position) <= range;

        if (inRange && Input.GetKey(interactKey))
            progress += Time.deltaTime / Mathf.Max(0.05f, holdSeconds);
        else
            progress = Mathf.Max(0f, progress - Time.deltaTime / Mathf.Max(0.05f, holdSeconds) * 2f);

        // Prompt + bar
        promptText.gameObject.SetActive(inRange);
        barRoot.SetActive(inRange);
        if (inRange)
        {
            promptText.text = $"Hold [{interactKey}] to activate";
            barFill.anchorMax = new Vector2(Mathf.Clamp01(progress), 1f);
        }

        if (progress >= 1f)
        {
            progress = 0f;
            OnInteractionComplete();
        }
    }

    private Transform CurrentTarget()
    {
        if (phase == Phase.WaitingForOrb) return centerOrb.transform;
        if (phase == Phase.FollowingWire && currentIndex >= 0) return plates[currentIndex].plate;
        return null;
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f; b.y = 0f;
        return Vector3.Distance(a, b);
    }

    // =========================================================================
    // Objective flow
    // =========================================================================
    private void OnInteractionComplete()
    {
        if (phase == Phase.WaitingForOrb)
        {
            // All outer plates done -> this last orb activates the central plate and wins
            if (activatedCount >= plates.Length)
            {
                Win();
                return;
            }

            currentIndex = order[activatedCount];
            StartCoroutine(Pop(centerOrb, false));
            StartCoroutine(RevealWire(plates[currentIndex]));
            SetPhase(Phase.FollowingWire);
        }
        else if (phase == Phase.FollowingWire)
        {
            var link = plates[currentIndex];
            link.activated = true;
            activatedCount++;
            OnPlateActivated?.Invoke(currentIndex);
            GrantPlateReward(activatedCount);

            SpawnPlateOrb(link);
            StartCoroutine(Pop(centerOrb, true));   // orb respawns on the central plate
            currentIndex = -1;
            SetPhase(Phase.WaitingForOrb);
        }
    }

    private void SetPhase(Phase p)
    {
        phase    = p;
        progress = 0f;

        counterText.text = $"Plates  {activatedCount} / {plates.Length}";

        switch (p)
        {
            case Phase.WaitingForOrb:
                objectiveText.text = activatedCount >= plates.Length
                    ? "All plates active - return to the central orb"
                    : "Activate the central orb";
                break;
            case Phase.FollowingWire:
                objectiveText.text = "Follow the glowing wire to the plate";
                break;
            case Phase.Won:
                objectiveText.text = "";
                break;
        }
    }

    private void GrantPlateReward(int count)
    {
        if (healAtPlateCount == null || System.Array.IndexOf(healAtPlateCount, count) < 0) return;

        if (playerHealth == null) playerHealth = FindFirstObjectByType<PlayerHealth>();
        if (playerHealth == null) return;

        int gained = playerHealth.Heal(healAmount);
        SessionLogger.Log("heal", gained.ToString(), $"plateCount={count}");
        ModifierToastUI.Post(gained > 0 ? $"+{gained} HP restored!" : "Health already full", true);
    }

    private void SpawnPlateOrb(PlateLink link)
    {
        var clone = Instantiate(centerOrb, centerOrb.transform.parent);
        clone.name = "ActivatedOrb";
        clone.transform.position   = OrbPositionFor(link);
        clone.transform.localScale = orbScale;
        StartCoroutine(Pop(clone, true));
    }

    /// <summary>
    /// Where the activated orb goes: out from the plate's visible face, so it works for
    /// floor plates AND plates mounted on a wall (or ceiling).
    /// </summary>
    private Vector3 OrbPositionFor(PlateLink link)
    {
        if (link.orbAnchor != null) return link.orbAnchor.position;

        PlateFrame f = GetPlateFrame(link.plate);
        Vector3 n = f.normal;

        if (Mathf.Abs(Vector3.Dot(n, Vector3.up)) > 0.7f)
        {
            // Floor/ceiling-type plate: orb sits on top
            if (n.y < 0f) n = -n;
        }
        else
        {
            // Wall-type plate: orb floats on the side that faces the room
            Vector3 toRoom = FlatDir(roomCenter - f.center);
            if (toRoom != Vector3.zero && Vector3.Dot(n, toRoom) < 0f) n = -n;
        }

        if (link.flipOrbSide) n = -n;
        return f.center + n * (f.halfThickness + orbSurfaceGap + orbSurfaceNudge);
    }

    private struct PlateFrame
    {
        public Vector3 center;        // world-space centre of the plate mesh
        public Vector3 normal;        // direction of the plate's thinnest axis (sign not decided yet)
        public float   halfThickness; // world-space half thickness
    }

    /// <summary>Finds a plate's centre, face normal (thinnest axis) and thickness from its mesh.</summary>
    private static PlateFrame GetPlateFrame(Transform plate)
    {
        var mf = plate.GetComponent<MeshFilter>();
        if (mf == null) mf = plate.GetComponentInChildren<MeshFilter>();

        if (mf == null || mf.sharedMesh == null)
            return new PlateFrame { center = plate.position, normal = plate.up, halfThickness = 0f };

        Transform t    = mf.transform;
        Bounds    b    = mf.sharedMesh.bounds;
        Vector3   ls   = t.lossyScale;
        Vector3   size = new Vector3(b.size.x * Mathf.Abs(ls.x), b.size.y * Mathf.Abs(ls.y), b.size.z * Mathf.Abs(ls.z));

        int thin = 0;
        for (int i = 1; i < 3; i++) if (size[i] < size[thin]) thin = i;

        return new PlateFrame
        {
            center        = t.TransformPoint(b.center),
            normal        = AxisDir(t, thin),
            halfThickness = size[thin] * 0.5f
        };
    }

    private static Vector3 AxisDir(Transform t, int axis) => axis == 0 ? t.right : axis == 1 ? t.up : t.forward;

    private static Vector3 FlatDir(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude < 1e-6f ? Vector3.zero : v.normalized;
    }

    private void Win()
    {
        phase = Phase.Won;
        OnWon?.Invoke();
        SetPhase(Phase.Won);
        counterText.text = $"Plates  {plates.Length} / {plates.Length}";
        promptText.gameObject.SetActive(false);
        barRoot.SetActive(false);

        float t = Time.timeSinceLevelLoad;
        statsText.text = $"Time: {(int)(t / 60f)}:{(int)(t % 60f):00}\nEnemies defeated: {GameOverUI.EnemiesDefeated}";
        victoryRoot.SetActive(true);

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

    // =========================================================================
    // Orb pop in / out
    // =========================================================================
    private IEnumerator Pop(GameObject go, bool appear, float duration = 0.4f)
    {
        var t = go.transform;
        if (appear) { t.localScale = Vector3.zero; go.SetActive(true); }

        float e = 0f;
        while (e < duration)
        {
            e += Time.deltaTime;
            float k = Mathf.Clamp01(e / duration);
            t.localScale = orbScale * (appear ? k : 1f - k);
            yield return null;
        }

        t.localScale = orbScale;   // full size again, ready for the next appearance
        if (!appear) go.SetActive(false);
    }

    // =========================================================================
    // Wire stripes
    // =========================================================================
    private void BuildStripes()
    {
        Bounds startBounds = BoundsOf(centerPlate != null ? centerPlate : centerOrb.transform);

        foreach (var link in plates)
        {
            link.stripes     = new List<GameObject>();
            link.stripeEnds  = new List<float>();
            link.revealSeconds = 0f;
            link.activated   = false;

            // Gather every cube from Wire Root and from the extra pieces (each may be a parent or a single piece)
            var pieces = new List<MeshFilter>();
            var seen   = new HashSet<MeshFilter>();
            void Collect(Transform root)
            {
                if (root == null) return;
                foreach (var m in root.GetComponentsInChildren<MeshFilter>())
                    if (m.sharedMesh != null && m.name != "WireStripe" && seen.Add(m))
                        pieces.Add(m);
            }
            Collect(link.wireRoot);
            if (link.extraWirePieces != null)
                foreach (var extra in link.extraWirePieces) Collect(extra);

            if (pieces.Count == 0)
            {
                Debug.LogWarning("ObjectiveManager: a plate has no wire pieces assigned.");
                continue;
            }

            // Follow the wire piece by piece (flat, up the wall, around corners...) starting at the centre
            pieces = OrderAlongPath(pieces, startBounds);

            var   lengths = new List<float>();
            float total   = 0f;
            foreach (var piece in pieces)
            {
                link.stripes.Add(MakeStripe(piece, out float len));
                lengths.Add(len);
                total += len;
            }

            float run = 0f;
            for (int i = 0; i < lengths.Count; i++)
            {
                run += lengths[i];
                link.stripeEnds.Add(total > 0f ? run / total : (i + 1f) / lengths.Count);
            }
            link.revealSeconds = Mathf.Clamp(total / Mathf.Max(0.1f, wireRevealSpeed), 0.4f, 8f);
        }
    }

    /// <summary>Nearest-neighbour walk: start at the piece closest to the centre, then always the touching/nearest piece.</summary>
    private List<MeshFilter> OrderAlongPath(List<MeshFilter> pieces, Bounds start)
    {
        var ordered   = new List<MeshFilter>();
        var remaining = new List<MeshFilter>(pieces);
        Bounds current = start;

        while (remaining.Count > 0)
        {
            int   best  = 0;
            float bestD = float.MaxValue;
            for (int i = 0; i < remaining.Count; i++)
            {
                float d = BoundsGap(current, BoundsOf(remaining[i].transform));
                if (d < bestD) { bestD = d; best = i; }
            }
            ordered.Add(remaining[best]);
            current = BoundsOf(remaining[best].transform);
            remaining.RemoveAt(best);
        }
        return ordered;
    }

    private static Bounds BoundsOf(Transform t)
    {
        var r = t.GetComponent<Renderer>();
        if (r == null) r = t.GetComponentInChildren<Renderer>();
        return r != null ? r.bounds : new Bounds(t.position, Vector3.zero);
    }

    private static float BoundsGap(Bounds a, Bounds b) =>
        Mathf.Sqrt(a.SqrDistance(b.ClosestPoint(a.center)));

    /// <summary>
    /// Builds a thin stripe along the piece's LONG axis, centred on its width, poking slightly out of its
    /// thin axis. Axes come from the piece's own shape, so it works flat, vertical, or at any angle.
    /// </summary>
    private GameObject MakeStripe(MeshFilter piece, out float worldLength)
    {
        Transform t    = piece.transform;
        Bounds    b    = piece.sharedMesh.bounds;
        Vector3   size = b.size;
        Vector3   ls   = t.lossyScale;
        Vector3   world = new Vector3(size.x * Mathf.Abs(ls.x), size.y * Mathf.Abs(ls.y), size.z * Mathf.Abs(ls.z));

        // Long axis = biggest world dimension
        int longAxis = 0;
        for (int i = 1; i < 3; i++) if (world[i] > world[longAxis]) longAxis = i;

        // Of the other two, the thinner one is the thickness, the other is the width
        int a = (longAxis + 1) % 3, c = (longAxis + 2) % 3;
        int thick = world[a] <= world[c] ? a : c;
        int wide  = thick == a ? c : a;

        // Rod-like piece (nearly square cross-section): face the stripe towards the viewer's side
        if (world[thick] > 0.7f * world[wide])
        {
            Vector3 longDir = AxisDir(t, longAxis);
            Vector3 pref = Mathf.Abs(Vector3.Dot(longDir, Vector3.up)) > 0.7f
                ? FlatDir(roomCenter - t.position)   // climbing a wall: show the room-facing side
                : Vector3.up;                         // running along: show the top
            if (pref == Vector3.zero) pref = Vector3.up;

            float da = Mathf.Abs(Vector3.Dot(AxisDir(t, a), pref));
            float dc = Mathf.Abs(Vector3.Dot(AxisDir(t, c), pref));
            thick = da >= dc ? a : c;
            wide  = thick == a ? c : a;
        }

        worldLength = world[longAxis];

        // A little extra length (up to 0.4 m) so stripes meet cleanly at corners
        float extend = Mathf.Min(world[wide], 0.4f);

        Vector3 scale = Vector3.one;
        scale[longAxis] = size[longAxis] + extend / Mathf.Max(0.0001f, Mathf.Abs(ls[longAxis]));
        scale[wide]     = Mathf.Max(0.0001f, size[wide] * stripeWidthFraction);
        scale[thick]    = size[thick] + 2f * stripeHeightOffset / Mathf.Max(0.0001f, Mathf.Abs(ls[thick]));

        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "WireStripe";
        Destroy(go.GetComponent<Collider>());

        go.transform.SetParent(t, false);
        go.transform.localPosition = b.center;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale    = scale;

        var r = go.GetComponent<Renderer>();
        r.sharedMaterial    = GetStripeMaterial();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows    = false;

        go.SetActive(false);
        return go;
    }

    private Material GetStripeMaterial()
    {
        if (stripeMaterial != null) return stripeMaterial;
        if (runtimeStripeMat != null) return runtimeStripeMat;

        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        if (sh == null) sh = Shader.Find("Sprites/Default");

        runtimeStripeMat = new Material(sh);
        runtimeStripeMat.color = stripeColor;
        if (runtimeStripeMat.HasProperty("_BaseColor")) runtimeStripeMat.SetColor("_BaseColor", stripeColor);
        return runtimeStripeMat;
    }

    /// <summary>Lights pieces in path order; timing is by length so the glow travels at a steady speed.</summary>
    private IEnumerator RevealWire(PlateLink link)
    {
        int n = link.stripes.Count;
        if (n == 0) yield break;

        float duration = Mathf.Max(0.01f, link.revealSeconds);
        float t = 0f;
        int shown = 0;
        while (shown < n)
        {
            t += Time.deltaTime;
            float frac = t / duration;
            while (shown < n)
            {
                float pieceStart = shown == 0 ? 0f : link.stripeEnds[shown - 1];
                if (pieceStart > frac) break;
                link.stripes[shown++].SetActive(true);
            }
            yield return null;
        }
    }

    // =========================================================================
    // UI (built in code, like the other HUD scripts)
    // =========================================================================
    private void EnsureEventSystem()
    {
        if (FindFirstObjectByType<EventSystem>() != null) return;
        new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    private void BuildUI()
    {
        var canvasGO = new GameObject("ObjectiveCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 60;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight  = 0.5f;
        Transform root = canvasGO.transform;

        // Top-centre: objective + counter
        objectiveText = MakeText(root, "", 34, new Vector2(0.5f, 1f), new Vector2(0, -40), new Vector2(1200, 50), Color.white);
        counterText   = MakeText(root, "", 28, new Vector2(0.5f, 1f), new Vector2(0, -85), new Vector2(600, 40), stripeColor);

        // Bottom-centre: prompt + progress bar
        promptText = MakeText(root, "", 32, new Vector2(0.5f, 0f), new Vector2(0, 150), new Vector2(800, 50), Color.white);

        barRoot = new GameObject("HoldBar", typeof(RectTransform), typeof(Image));
        barRoot.transform.SetParent(root, false);
        var brt = barRoot.GetComponent<RectTransform>();
        brt.anchorMin = brt.anchorMax = brt.pivot = new Vector2(0.5f, 0f);
        brt.sizeDelta = new Vector2(360, 18);
        brt.anchoredPosition = new Vector2(0, 120);
        var bg = barRoot.GetComponent<Image>();
        bg.color = new Color(0f, 0f, 0f, 0.6f);
        bg.raycastTarget = false;

        var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(barRoot.transform, false);
        barFill = fill.GetComponent<RectTransform>();
        barFill.anchorMin = Vector2.zero;
        barFill.anchorMax = new Vector2(0f, 1f);
        barFill.offsetMin = new Vector2(2, 2);
        barFill.offsetMax = new Vector2(-2, -2);
        var fi = fill.GetComponent<Image>();
        fi.color = stripeColor;
        fi.raycastTarget = false;

        promptText.gameObject.SetActive(false);
        barRoot.SetActive(false);

        // Victory panel
        victoryRoot = new GameObject("VictoryPanel", typeof(RectTransform), typeof(Image));
        victoryRoot.transform.SetParent(root, false);
        var vrt = victoryRoot.GetComponent<RectTransform>();
        vrt.anchorMin = Vector2.zero; vrt.anchorMax = Vector2.one;
        vrt.offsetMin = vrt.offsetMax = Vector2.zero;
        victoryRoot.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.78f);

        var mid = new Vector2(0.5f, 0.5f);
        MakeText(victoryRoot.transform, "YOU WIN", 110, mid, new Vector2(0, 230), new Vector2(1200, 330), stripeColor);
        statsText = MakeText(victoryRoot.transform, "", 44, mid, new Vector2(0, 60), new Vector2(1200, 132), Color.white);
        MakeButton(victoryRoot.transform, "Restart", new Vector2(-190, -130), Restart);
        MakeButton(victoryRoot.transform, "Quit",    new Vector2( 190, -130), Quit);
        victoryRoot.SetActive(false);
    }

    private Text MakeText(Transform parent, string content, int size, Vector2 anchor, Vector2 pos, Vector2 sizeDelta, Color color)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = rt.pivot = anchor;
        rt.sizeDelta = sizeDelta;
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

        var t = MakeText(go.transform, label, 40, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(300, 80), Color.white);
        t.raycastTarget = false;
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
}