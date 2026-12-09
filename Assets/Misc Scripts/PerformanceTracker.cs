using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Measures how the player is doing from gameplay alone (no EEG).
/// Produces Score in [-1, 1]:  +1 = dominating, 0 = on pace, -1 = struggling.
/// Created automatically by EEGStressManager. Also logs raw gameplay events for the experiment.
///
/// Components (each -1..+1, relative to the "expected" values below):
///   Hits taken / min  - fewer than expected = good
///   Low health        - only counts when HP is low (HP never regenerates, so it can't bias early)
///   Kills / min       - only while enemies are alive
///   Accuracy          - balls that hit / balls fired (needs >= 4 shots in the window)
///   Objective pace    - seconds per plate vs target
/// Components that don't apply right now are dropped and the weights renormalise.
/// </summary>
public class PerformanceTracker : MonoBehaviour
{
    [Header("Rolling window")]
    public float windowSeconds = 30f;

    [Header("Expected pace — tune from playtests")]
    public float expectedHitsPerMinute  = 3f;
    public float expectedKillsPerMinute = 2f;
    [Range(0.05f, 1f)] public float expectedAccuracy = 0.4f;
    public float targetSecondsPerPlate  = 60f;
    public int   lowHpThreshold         = 2;

    [Header("Weights")]
    public float weightHits     = 0.35f;
    public float weightHealth   = 0.15f;
    public float weightKills    = 0.20f;
    public float weightAccuracy = 0.10f;
    public float weightPace     = 0.20f;

    // ---- Outputs ----
    public float Score        { get; private set; }
    public bool  Available    { get; private set; }
    public int   AliveEnemies { get; private set; }
    public int   Hp           => health != null ? health.CurrentHP : -1;
    public float CHits { get; private set; }
    public float CHealth { get; private set; }
    public float CKills { get; private set; }
    public float CAccuracy { get; private set; }
    public float CPace { get; private set; }

    private readonly Queue<float> hitsTaken = new Queue<float>();
    private readonly Queue<float> kills     = new Queue<float>();
    private readonly Queue<float> shots     = new Queue<float>();
    private readonly Queue<float> enemyHits = new Queue<float>();

    private PlayerHealth health;
    private int   lastHp;
    private float stepStart;
    private float lastCycleTime;
    private bool  completedAny;
    private float recomputeTimer;
    private float aliveTimer;

    void Awake()
    {
        stepStart = Time.time;
    }

    void OnEnable()
    {
        TargetHitCounter.OnEnemyHit    += HandleEnemyHit;
        TargetHitCounter.OnEnemyKilled += HandleEnemyKilled;
        PlayerShooter.OnShotFired      += HandleShot;
        ObjectiveManager.OnPlateActivated += HandlePlate;
        ObjectiveManager.OnWon            += HandleWon;
    }

    void OnDisable()
    {
        TargetHitCounter.OnEnemyHit    -= HandleEnemyHit;
        TargetHitCounter.OnEnemyKilled -= HandleEnemyKilled;
        PlayerShooter.OnShotFired      -= HandleShot;
        ObjectiveManager.OnPlateActivated -= HandlePlate;
        ObjectiveManager.OnWon            -= HandleWon;
    }

    void Start()
    {
        health = FindFirstObjectByType<PlayerHealth>();
        if (health != null)
        {
            lastHp = health.CurrentHP;
            health.OnHealthChanged += HandleHp;
            health.OnDeath         += HandleDeath;
        }
    }

    void OnDestroy()
    {
        if (health != null)
        {
            health.OnHealthChanged -= HandleHp;
            health.OnDeath         -= HandleDeath;
        }
    }

    // ---- Event handlers ----------------------------------------------------
    private void HandleHp(int cur, int max)
    {
        if (cur < lastHp)
        {
            hitsTaken.Enqueue(Time.time);
            SessionLogger.Log("player_hit", cur.ToString(), $"max={max}");
        }
        lastHp = cur;
    }

    private void HandleEnemyHit(int dmg)
    {
        enemyHits.Enqueue(Time.time);
        SessionLogger.Log("enemy_hit", dmg.ToString());
    }

    private void HandleEnemyKilled()
    {
        kills.Enqueue(Time.time);
        SessionLogger.Log("enemy_killed", GameOverUI.EnemiesDefeated.ToString());
    }

    private void HandleShot()
    {
        shots.Enqueue(Time.time);
        SessionLogger.Log("shot_fired");
    }

    private void HandlePlate(int plateIndex)
    {
        lastCycleTime = Time.time - stepStart;
        stepStart     = Time.time;
        completedAny  = true;
        SessionLogger.Log("plate_activated", lastCycleTime.ToString("F1"), $"plate={plateIndex}");
    }

    private void HandleWon()   => SessionLogger.Log("win",   Time.timeSinceLevelLoad.ToString("F1"));
    private void HandleDeath() => SessionLogger.Log("death", Time.timeSinceLevelLoad.ToString("F1"));

    // ---- Scoring -----------------------------------------------------------
    void Update()
    {
        aliveTimer -= Time.deltaTime;
        if (aliveTimer <= 0f)
        {
            aliveTimer   = 1f;
            AliveEnemies = FindObjectsByType<EnemyAI>(FindObjectsSortMode.None).Length;
        }

        recomputeTimer -= Time.deltaTime;
        if (recomputeTimer > 0f) return;
        recomputeTimer = 0.25f;
        Recompute();
    }

    private static void Prune(Queue<float> q, float cutoff)
    {
        while (q.Count > 0 && q.Peek() < cutoff) q.Dequeue();
    }

    private void Recompute()
    {
        float now    = Time.time;
        float cutoff = now - windowSeconds;
        Prune(hitsTaken, cutoff); Prune(kills, cutoff); Prune(shots, cutoff); Prune(enemyHits, cutoff);

        // Seconds the window actually covers (so rates aren't understated early on)
        float span = Mathf.Clamp(Time.timeSinceLevelLoad, 5f, windowSeconds);

        float sum = 0f, wsum = 0f;
        CHits = CHealth = CKills = CAccuracy = CPace = 0f;

        // Hits taken (only meaningful when something could shoot you)
        if (AliveEnemies > 0 || hitsTaken.Count > 0)
        {
            float hpm = hitsTaken.Count / span * 60f;
            CHits = Mathf.Clamp((expectedHitsPerMinute - hpm) / Mathf.Max(0.01f, expectedHitsPerMinute), -1f, 1f);
            sum += CHits * weightHits; wsum += weightHits;
        }

        // Low health
        if (health != null && health.CurrentHP <= lowHpThreshold)
        {
            CHealth = -1f;
            sum += CHealth * weightHealth; wsum += weightHealth;
        }

        // Kill rate (only while there's something to kill)
        if (AliveEnemies > 0)
        {
            float kpm = kills.Count / span * 60f;
            CKills = Mathf.Clamp((kpm - expectedKillsPerMinute) / Mathf.Max(0.01f, expectedKillsPerMinute), -1f, 1f);
            sum += CKills * weightKills; wsum += weightKills;
        }

        // Accuracy
        if (shots.Count >= 4)
        {
            float acc = Mathf.Clamp01(enemyHits.Count / (float)shots.Count);
            CAccuracy = Mathf.Clamp((acc - expectedAccuracy) / expectedAccuracy, -1f, 1f);
            sum += CAccuracy * weightAccuracy; wsum += weightAccuracy;
        }

        // Objective pace
        float elapsed = now - stepStart;
        float target  = Mathf.Max(1f, targetSecondsPerPlate);
        if (!completedAny)
        {
            if (elapsed > target)   // only counts against you until the first plate is done
            {
                CPace = Mathf.Clamp((target - elapsed) / target, -1f, 0f);
                sum += CPace * weightPace; wsum += weightPace;
            }
        }
        else
        {
            float eff = Mathf.Max(elapsed, lastCycleTime);   // a slow current step counts as soon as it runs long
            CPace = Mathf.Clamp((target - eff) / target, -1f, 1f);
            sum += CPace * weightPace; wsum += weightPace;
        }

        Available = wsum > 0f;
        Score     = Available ? sum / wsum : 0f;
    }
}