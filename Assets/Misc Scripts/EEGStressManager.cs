using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Central authority for difficulty (DDA). Other scripts keep reading the same properties
/// (RapidFireActive, StressTier, ...) no matter which DDA is running.
///
/// Exactly ONE method is active per session (ActiveMode):
///   EEG          - difficulty follows the player's focus (band-OSC ratio)
///   Performance  - difficulty follows gameplay results (PerformanceTracker score)
///   None         - control condition, no DDA at all
/// The player is never told which one is running. Nothing on screen differs between modes;
/// the same six modifiers are used, so the only difference is WHAT triggers them.
///
/// Shared mechanism (identical for both methods, so the comparison is fair):
///   a "signal" decides whether the player should be pushed HARDER or EASIER.
///   Two pressure meters build while the signal sits in the harder/easier zone (deeper = faster) and drain
///   x pressureDecayMultiplier otherwise. A full meter fires a modifier; the opposite kind is swapped in
///   immediately, the same kind runs out and renews after postModifierCooldown if still warranted.
///
///   EEG:         focus < unfocusThreshold      -> HARDER      focus > overFocusThreshold -> EASIER
///   Performance: score > perfHarderThreshold   -> HARDER      score < perfEasierThreshold -> EASIER
///                (doing too well)                              (struggling)
///
/// HOW THE EXPERIMENTER PICKS THE MODE (priority high -> low):
///   1. command line:  -ddamode eeg | performance | none      (builds)
///   2. hotkey F10 cycles the mode, applied on the next Restart (console message only, nothing on screen)
///   3. the Inspector field "Dda Mode"
///
/// Every session is logged to CSV by SessionLogger (see persistentDataPath/DDA_Logs).
/// </summary>
public class EEGStressManager : MonoBehaviour
{
    public static EEGStressManager Instance { get; private set; }

    public enum DdaMode     { EEG, Performance, None }
    public enum DdaModifier { None, StaminaDrain, RapidFire, FastProjectile, SlowFire, SlowProjectile, StaminaBoost, Shield }
    public enum Zone        { Neutral, Harder, Easier }
    public enum DebugMoodOverride { Live, ForceUnfocused, ForceOverFocused }

    /// <summary>Fired when a DDA modifier starts: (which one, true = harder / false = easier). Used by the HUD message.</summary>
    public static event System.Action<DdaModifier, bool> OnModifierStarted;
    /// <summary>Fired when the shield absorbs a hit (used for the screen-edge flash).</summary>
    public static event System.Action OnShieldBlocked;

    // Survives scene reloads within one play session (set by the hotkey)
    private static DdaMode? sessionModeOverride = null;

    [Header("References")]
    public EEGOscReceiver      eegReceiver;
    public FirstPersonMovement player;

    [Header("Experiment (keep hidden from participants)")]
    [Tooltip("Default mode. Overridden by the command line or the F10 hotkey")]
    public DdaMode ddaMode = DdaMode.EEG;
    public bool    allowCommandLineOverride = true;
    public bool    allowExperimenterHotkey  = true;
    public KeyCode modeHotkey = KeyCode.F10;
    [Tooltip("Written to the log file header")]
    public string  participantId = "";
    [Tooltip("Seconds between snapshot rows in the log")]
    public float   sampleLogInterval = 2f;

    [Header("Shared DDA timing")]
    [Tooltip("Seconds of gameplay before pressure starts building")]
    public float ddaStartDelay = 15f;
    [Tooltip("Seconds of sustained off-zone signal needed to fire a modifier (at normal depth)")]
    public float pressureToTrigger = 8f;
    [Tooltip("Pressure drains this many times faster than it builds when back in the neutral zone")]
    public float pressureDecayMultiplier = 1.5f;
    [Tooltip("Build-rate multiplier at maximum depth (1 = depth doesn't matter)")]
    [Range(1f, 3f)] public float maxSeverityMultiplier = 2f;
    [Tooltip("Gap after a modifier expires before the next one may start")]
    public float postModifierCooldown = 5f;
    public float modifierDurationMin = 10f;
    public float modifierDurationMax = 15f;

    [Header("EEG method")]
    [Tooltip("Time constant (s) of the focus smoothing. Lower = faster, noisier")]
    public float smoothingTau = 4f;
    [Tooltip("ON with the real headset: EEG DDA pauses while no packets arrive. OFF = no-EEG test mode")]
    public bool  requireLiveSignal = false;
    [Tooltip("Smoothed focus below this = not focused -> harder")]
    public float unfocusThreshold   = 0.40f;
    [Tooltip("Tier 1 cutoff (passive: 2 damage balls)")]
    public float moderateThreshold  = 0.65f;
    [Tooltip("Smoothed focus above this = past healthy -> easier. Also tier 2 (green bullets + 3 damage)")]
    public float overFocusThreshold = 0.85f;

    [Header("Performance method")]
    [Tooltip("Score at/above this = doing too well -> harder")]
    [Range(0.05f, 0.95f)]  public float perfHarderThreshold   =  0.40f;
    [Tooltip("Score at/below this = struggling -> easier (also passive tier 2)")]
    [Range(-0.95f, -0.05f)] public float perfEasierThreshold  = -0.30f;
    [Tooltip("Score at/below this = mild struggle (passive tier 1)")]
    [Range(-0.95f, 0f)]    public float perfModerateThreshold = -0.15f;

    [Header("─── Debug Overrides (leave OFF during experiments) ──────")]
    public DebugMoodOverride debugMood = DebugMoodOverride.Live;   // EEG method only
    public bool DebugHighStress     = false;
    public bool DebugStaminaDrain   = false;
    public bool DebugRapidFire      = false;
    public bool DebugFastProjectile = false;
    public bool DebugSlowFire       = false;
    public bool DebugSlowProjectile = false;
    public bool DebugStaminaBoost   = false;
    public bool DebugShield         = false;   // stays up and never breaks

    // =========================================================================
    // Public state
    // =========================================================================
    public DdaMode     ActiveMode     { get; private set; } = DdaMode.EEG;
    public int         StressTier     { get; private set; } = 0;
    public DdaModifier ActiveModifier { get; private set; } = DdaModifier.None;
    public Zone        CurrentZone    { get; private set; } = Zone.Neutral;
    public float       SmoothedFocus  { get; private set; } = 0f;
    public float       PerformanceScore => tracker != null ? tracker.Score : 0f;

    public bool RapidFireActive      => ActiveModifier == DdaModifier.RapidFire      || DebugRapidFire;
    public bool FastProjectileActive => ActiveModifier == DdaModifier.FastProjectile || DebugFastProjectile;
    public bool StaminaDrainActive   => ActiveModifier == DdaModifier.StaminaDrain   || DebugStaminaDrain;
    public bool SlowFireActive       => ActiveModifier == DdaModifier.SlowFire       || DebugSlowFire;
    public bool SlowProjectileActive => ActiveModifier == DdaModifier.SlowProjectile || DebugSlowProjectile;
    public bool StaminaBoostActive   => ActiveModifier == DdaModifier.StaminaBoost   || DebugStaminaBoost;
    public bool ShieldActive         => ActiveModifier == DdaModifier.Shield         || DebugShield;

    public float ModifierTimeRemaining  => Mathf.Max(0f, modifierTimer);
    public float HarderBuildFraction    => pressureToTrigger > 0f ? Mathf.Clamp01(hardPressure / pressureToTrigger) : 0f;
    public float EasierBuildFraction    => pressureToTrigger > 0f ? Mathf.Clamp01(easyPressure / pressureToTrigger) : 0f;
    public float UnfocusBuildFraction   => HarderBuildFraction;   // kept for older UI code

    // =========================================================================
    // Private state
    // =========================================================================
    private PerformanceTracker tracker;
    private float gameTime;
    private bool  seeded;
    private bool  inHarder, inEasier;
    private float harderDepth, easierDepth;
    private float hardPressure, easyPressure;
    private float modifierTimer, cooldownTimer, sampleTimer;
    private DdaModifier lastModifier = DdaModifier.None;

    private static readonly DdaModifier[] HarderPool =
        { DdaModifier.StaminaDrain, DdaModifier.RapidFire, DdaModifier.FastProjectile };
    private static readonly DdaModifier[] EasierPool =
        { DdaModifier.SlowFire, DdaModifier.SlowProjectile, DdaModifier.StaminaBoost, DdaModifier.Shield };

    // =========================================================================
    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        if (eegReceiver == null) eegReceiver = FindFirstObjectByType<EEGOscReceiver>();
        if (player      == null) player      = FindFirstObjectByType<FirstPersonMovement>();

        tracker = GetComponent<PerformanceTracker>();
        if (tracker == null) tracker = gameObject.AddComponent<PerformanceTracker>();

        ActiveMode = ResolveMode();
    }

    void Start()
    {
        SessionLogger.Begin(this, ActiveMode.ToString());
        SessionLogger.Log("session_start", ActiveMode.ToString(), $"participant={participantId};wallclock={System.DateTime.Now:O}");
        Debug.Log($"[DDA] Active mode: {ActiveMode}");

        if (debugMood != DebugMoodOverride.Live || DebugHighStress || DebugStaminaDrain || DebugRapidFire ||
            DebugFastProjectile || DebugSlowFire || DebugSlowProjectile || DebugStaminaBoost || DebugShield)
        {
            Debug.LogWarning("[DDA] Debug overrides are ON - this session is not valid for comparison.");
            SessionLogger.Log("warning", "debug_overrides_on");
        }
    }

    void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
            SessionLogger.End(this);
        }
    }

    private DdaMode ResolveMode()
    {
        DdaMode m = ddaMode;
        if (allowExperimenterHotkey && sessionModeOverride.HasValue) m = sessionModeOverride.Value;

        if (allowCommandLineOverride)
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "-participant", System.StringComparison.OrdinalIgnoreCase))
                    participantId = args[i + 1];
                if (!string.Equals(args[i], "-ddamode", System.StringComparison.OrdinalIgnoreCase)) continue;
                switch (args[i + 1].ToLowerInvariant())
                {
                    case "eeg":                      m = DdaMode.EEG;         break;
                    case "perf": case "performance": m = DdaMode.Performance; break;
                    case "none": case "off":         m = DdaMode.None;        break;
                }
            }
        }
        return m;
    }

    // =========================================================================
    void Update()
    {
        float dt = Time.deltaTime;
        gameTime += dt;

        HandleHotkey();
        UpdateSmoothedFocus(dt);   // always tracked so EEG can be logged in every mode
        ComputeSignal();
        TickModifier(dt);
        SampleLog(dt);

        if (ActiveMode == DdaMode.None) return;
        if (gameTime < ddaStartDelay)   return;

        if (ActiveMode == DdaMode.EEG && requireLiveSignal && debugMood == DebugMoodOverride.Live
            && eegReceiver != null && !eegReceiver.HasSignal)
            return;

        UpdatePressure(dt);
        TryTrigger();
    }

    private void HandleHotkey()
    {
        if (!allowExperimenterHotkey || !Input.GetKeyDown(modeHotkey)) return;
        DdaMode current = sessionModeOverride ?? ActiveMode;
        DdaMode next    = (DdaMode)(((int)current + 1) % 3);
        sessionModeOverride = next;
        Debug.Log($"[DDA] Mode for the NEXT restart: {next}  (current run stays {ActiveMode})");
    }

    // -------------------------------------------------------------------------
    // Signals
    // -------------------------------------------------------------------------
    private void UpdateSmoothedFocus(float dt)
    {
        float target;
        bool  haveInput;

        if      (debugMood == DebugMoodOverride.ForceUnfocused)   { target = 0f; haveInput = true; }
        else if (debugMood == DebugMoodOverride.ForceOverFocused) { target = 1f; haveInput = true; }
        else
        {
            target    = eegReceiver != null ? eegReceiver.RawRatio : 0f;
            haveInput = eegReceiver != null && eegReceiver.HasSignal;
        }

        if (!seeded && haveInput) { SmoothedFocus = target; seeded = true; }

        float a = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, smoothingTau));
        SmoothedFocus = Mathf.Lerp(SmoothedFocus, target, a);
    }

    /// <summary>Turns the active method's signal into harder/easier zones plus the passive tier.</summary>
    private void ComputeSignal()
    {
        inHarder = inEasier = false;
        harderDepth = easierDepth = 0f;
        int tier = 0;

        switch (ActiveMode)
        {
            case DdaMode.EEG:
            {
                float s = SmoothedFocus;
                if (s < unfocusThreshold)
                {
                    inHarder    = true;
                    harderDepth = Mathf.Clamp01((unfocusThreshold - s) / Mathf.Max(0.01f, unfocusThreshold));
                }
                else if (s > overFocusThreshold)
                {
                    inEasier    = true;
                    easierDepth = Mathf.Clamp01((s - overFocusThreshold) / Mathf.Max(0.01f, 1f - overFocusThreshold));
                }

                if      (s >= overFocusThreshold) tier =  2;
                else if (s >= moderateThreshold)  tier =  1;
                else if (s >= unfocusThreshold)   tier =  0;
                else                              tier = -1;
                break;
            }

            case DdaMode.Performance:
            {
                if (tracker != null && tracker.Available && gameTime >= ddaStartDelay)
                {
                    float p = tracker.Score;
                    if (p >= perfHarderThreshold)
                    {
                        inHarder    = true;
                        harderDepth = Mathf.Clamp01((p - perfHarderThreshold) / Mathf.Max(0.01f, 1f - perfHarderThreshold));
                    }
                    else if (p <= perfEasierThreshold)
                    {
                        inEasier    = true;
                        easierDepth = Mathf.Clamp01((perfEasierThreshold - p) / Mathf.Max(0.01f, 1f + perfEasierThreshold));
                    }

                    // Passive assist mirrors the EEG one: it goes to a player who is struggling
                    if      (p <= perfEasierThreshold)  tier = 2;
                    else if (p <= perfModerateThreshold) tier = 1;
                }
                break;
            }
        }

        if (DebugHighStress && tier < 2) tier = 2;
        StressTier = tier;
    }

    // -------------------------------------------------------------------------
    // Pressure meters (shared by both methods)
    // -------------------------------------------------------------------------
    private void UpdatePressure(float dt)
    {
        float decay = dt * pressureDecayMultiplier;

        if (inHarder)
        {
            CurrentZone   = Zone.Harder;
            hardPressure += dt * Mathf.Lerp(1f, maxSeverityMultiplier, harderDepth);
            easyPressure -= decay;
        }
        else if (inEasier)
        {
            CurrentZone   = Zone.Easier;
            easyPressure += dt * Mathf.Lerp(1f, maxSeverityMultiplier, easierDepth);
            hardPressure -= decay;
        }
        else
        {
            CurrentZone   = Zone.Neutral;
            hardPressure -= decay;
            easyPressure -= decay;
        }

        hardPressure = Mathf.Clamp(hardPressure, 0f, pressureToTrigger);
        easyPressure = Mathf.Clamp(easyPressure, 0f, pressureToTrigger);
    }

    private void TryTrigger()
    {
        bool wantHarder;
        if      (hardPressure >= pressureToTrigger) wantHarder = true;
        else if (easyPressure >= pressureToTrigger) wantHarder = false;
        else return;

        if (ActiveModifier != DdaModifier.None)
        {
            if (IsHarder(ActiveModifier) == wantHarder) return;   // same direction: let it run
            EndModifier(startCooldown: false);                     // opposite direction: swap now
        }
        else if (cooldownTimer > 0f) return;

        var pool = new List<DdaModifier>(wantHarder ? HarderPool : EasierPool);
        if (pool.Count > 1) pool.Remove(lastModifier);

        DdaModifier chosen   = pool[Random.Range(0, pool.Count)];
        float       duration = Random.Range(modifierDurationMin, modifierDurationMax);

        hardPressure = 0f;
        easyPressure = 0f;

        ActiveModifier = chosen;
        modifierTimer  = duration;
        lastModifier   = chosen;
        OnModifierStarted?.Invoke(chosen, wantHarder);

        float signal = ActiveMode == DdaMode.EEG ? SmoothedFocus : PerformanceScore;
        Debug.Log($"[DDA/{ActiveMode}] signal={signal:F2} -> {chosen} for {duration:F1}s");
        SessionLogger.Log("modifier_start", chosen.ToString(),
            $"direction={(wantHarder ? "harder" : "easier")};signal={signal:F3};duration={duration:F1}");
    }

    private static bool IsHarder(DdaModifier m) =>
        m == DdaModifier.StaminaDrain || m == DdaModifier.RapidFire || m == DdaModifier.FastProjectile;

    // -------------------------------------------------------------------------
    // Modifier lifetime
    // -------------------------------------------------------------------------
    private void TickModifier(float dt)
    {
        if (ActiveModifier == DdaModifier.None)
        {
            if (cooldownTimer > 0f) cooldownTimer -= dt;
            return;
        }

        modifierTimer -= dt;
        if (modifierTimer <= 0f)
            EndModifier(startCooldown: true);
    }

    /// <summary>
    /// Called by PlayerHealth for every hit that would land. If the Shield is up it absorbs the hit and breaks.
    /// </summary>
    public bool TryConsumeShield()
    {
        if (DebugShield)
        {
            OnShieldBlocked?.Invoke();
            return true;
        }
        if (ActiveModifier != DdaModifier.Shield) return false;

        SessionLogger.Log("shield_blocked");
        EndModifier(startCooldown: true, reason: "shield_broken");
        OnShieldBlocked?.Invoke();
        return true;
    }

    private void EndModifier(bool startCooldown, string reason = null)
    {
        SessionLogger.Log("modifier_end", ActiveModifier.ToString(), reason ?? (startCooldown ? "expired" : "swapped"));
        ActiveModifier = DdaModifier.None;
        modifierTimer  = 0f;
        cooldownTimer  = startCooldown ? postModifierCooldown : 0f;
    }

    // -------------------------------------------------------------------------
    // Logging snapshot (both signals are always recorded, whichever mode is active)
    // -------------------------------------------------------------------------
    private void SampleLog(float dt)
    {
        sampleTimer += dt;
        if (sampleTimer < sampleLogInterval) return;
        sampleTimer = 0f;

        float eegRaw = eegReceiver != null ? eegReceiver.RawRatio : 0f;
        int   sig    = (eegReceiver != null && eegReceiver.HasSignal) ? 1 : 0;
        float perf   = PerformanceScore;
        float active = ActiveMode == DdaMode.EEG ? SmoothedFocus : perf;

        SessionLogger.Log("sample", active.ToString("F3"),
            $"eegRaw={eegRaw:F3};eegSmoothed={SmoothedFocus:F3};eegSignal={sig};perf={perf:F3};" +
            $"hardP={HarderBuildFraction:F2};easyP={EasierBuildFraction:F2};mod={ActiveModifier};" +
            $"hp={(tracker != null ? tracker.Hp : -1)};alive={(tracker != null ? tracker.AliveEnemies : 0)};" +
            $"cHits={(tracker != null ? tracker.CHits : 0):F2};cKills={(tracker != null ? tracker.CKills : 0):F2};" +
            $"cAcc={(tracker != null ? tracker.CAccuracy : 0):F2};cPace={(tracker != null ? tracker.CPace : 0):F2}");
    }
}