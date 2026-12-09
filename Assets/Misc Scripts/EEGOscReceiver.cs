using System.Collections.Generic;
using System.Threading;
using OscJack;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

public class EEGOscReceiver : MonoBehaviour
{
    public int listenPort = 6969;
    OscServer server;

    // --- Simulation Toggle (0-1 scale, matches band-OSC.py) ---
    public bool  simulateEEG     = false;
    public float simulationSpeed = 0.05f;

    [Header("Signal detection")]
    [Tooltip("Seconds without an OSC packet before the signal counts as lost")]
    public float signalTimeout = 5f;

    private float rawEegRatio = 0f;
    public  float eegRatio    = 0f;      // smoothed (10 packets), for display / legacy
    /// <summary>Latest packet value, unsmoothed. EEGStressManager does its own faster smoothing.</summary>
    public  float RawRatio    => rawEegRatio;

    public int smoothingWindowSize = 10; // ~15 s of EEG (one packet per ~1.5 s)
    private Queue<float> ratioWindow = new Queue<float>();
    private readonly object windowLock = new object();

    // Legacy field (FirstPersonMovement fallback only). Thresholds match EEGStressManager.
    public int stressMode = 0;
    public int ballDamage = 1;
    private int lastStressMode = 0;

    // OSC callbacks run on a worker thread, so Time.time can't be used there.
    private static readonly Stopwatch clock = Stopwatch.StartNew();
    private long lastPacketMs = -1;

    /// <summary>True when simulating, or when a packet arrived within signalTimeout.</summary>
    public bool HasSignal
    {
        get
        {
            if (simulateEEG) return true;
            long last = Interlocked.Read(ref lastPacketMs);
            return last >= 0 && (clock.ElapsedMilliseconds - last) < signalTimeout * 1000f;
        }
    }

    void Start()
    {
        if (!simulateEEG)
        {
            server = new OscServer(listenPort);
            server.MessageDispatcher.AddCallback(
                "/eeg_ratio",
                (string address, OscDataHandle data) =>
                {
                    Interlocked.Exchange(ref lastPacketMs, clock.ElapsedMilliseconds);
                    ReceiveEEG(data.GetElementAsFloat(0));
                }
            );
        }
    }

    void Update()
    {
        if (simulateEEG) ReceiveEEG(SimulateEegRatio());

        var mgr = EEGStressManager.Instance;

        // Passive tier comes from the manager so thresholds live in one place.
        int newStressMode = mgr != null ? Mathf.Max(0, mgr.StressTier) : 0;
        if (newStressMode != lastStressMode)
        {
            stressMode     = newStressMode;
            lastStressMode = newStressMode;
        }

        // Tier 0 = 1 dmg, tier 1 = 2 dmg, tier 2 (past healthy focus) = 3 dmg
        ballDamage = stressMode + 1;

        transform.localScale = Vector3.one * (1.0f + eegRatio);
    }

    private void ReceiveEEG(float value)
    {
        rawEegRatio = value;
        lock (windowLock)
        {
            ratioWindow.Enqueue(rawEegRatio);
            if (ratioWindow.Count > smoothingWindowSize) ratioWindow.Dequeue();

            float sum = 0f;
            foreach (var v in ratioWindow) sum += v;
            eegRatio = sum / ratioWindow.Count;
        }
    }

    private float simulatedBase = 0.5f;
    private float velocity      = 0f;

    private float SimulateEegRatio()
    {
        velocity += Random.Range(-0.05f, 0.05f) * simulationSpeed;
        velocity  = Mathf.Clamp(velocity, -0.02f, 0.02f);
        simulatedBase += velocity;
        simulatedBase  = Mathf.Clamp(simulatedBase, 0.05f, 1.0f);   // full 0-1 range so every DDA zone is reachable
        return simulatedBase;
    }

    void OnDestroy() { server?.Dispose(); }
}