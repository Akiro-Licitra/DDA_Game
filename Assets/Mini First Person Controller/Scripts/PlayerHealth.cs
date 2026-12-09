using System;
using UnityEngine;

/// <summary>
/// Put this on the Player root (same object as FirstPersonMovement, tag "Player").
/// Enemy pellets call TakeDamage(). When HP hits 0, OnDeath fires once (GameOverUI listens).
/// </summary>
public class PlayerHealth : MonoBehaviour
{
    public int   maxHP = 8;
    [Tooltip("Seconds of invulnerability after taking a hit")]
    public float invulnerabilityTime = 0.5f;

    public int  CurrentHP { get; private set; }
    public bool IsDead    { get; private set; }

    public event Action OnDeath;
    public event Action<int, int> OnHealthChanged;   // (current, max)
    public event Action OnDamageBlocked;             // the Shield absorbed a hit

    private float invulnUntil = 0f;

    void Awake()
    {
        CurrentHP = maxHP;
        IsDead    = false;
    }

    public void TakeDamage(int amount)
    {
        if (IsDead || amount <= 0) return;
        if (Time.time < invulnUntil) return;

        // DDA Shield: absorbs this hit and breaks
        if (EEGStressManager.Instance != null && EEGStressManager.Instance.TryConsumeShield())
        {
            invulnUntil = Time.time + invulnerabilityTime;
            OnDamageBlocked?.Invoke();
            return;
        }

        CurrentHP   = Mathf.Max(0, CurrentHP - amount);
        invulnUntil = Time.time + invulnerabilityTime;
        OnHealthChanged?.Invoke(CurrentHP, maxHP);

        if (CurrentHP == 0)
        {
            IsDead = true;
            OnDeath?.Invoke();
        }
    }

    /// <summary>Restores HP up to maxHP. Returns how much was actually gained.</summary>
    public int Heal(int amount)
    {
        if (IsDead || amount <= 0) return 0;
        int before = CurrentHP;
        CurrentHP  = Mathf.Min(maxHP, CurrentHP + amount);
        int gained = CurrentHP - before;
        if (gained > 0) OnHealthChanged?.Invoke(CurrentHP, maxHP);
        return gained;
    }

    // Right-click the component header in the Inspector (Play mode) to test game over.
    [ContextMenu("Test: take 1 damage")]
    private void TestDamage() => TakeDamage(1);
}