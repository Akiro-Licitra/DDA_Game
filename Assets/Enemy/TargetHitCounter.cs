using UnityEngine;

/// <summary>
/// Reads damage from the incoming PlayerBall rather than from EEG directly.
/// Reports kills to GameOverUI for the end-of-run stats.
/// </summary>
public class TargetHitCounter : MonoBehaviour
{
    public int targetHP = 6;

    /// <summary>Fired for every ball hit on any enemy (damage dealt). Used by PerformanceTracker.</summary>
    public static event System.Action<int> OnEnemyHit;
    /// <summary>Fired once when an enemy dies.</summary>
    public static event System.Action OnEnemyKilled;

    private bool dead = false;

    private void OnCollisionEnter(Collision collision)
    {
        CheckBall(collision.gameObject);
    }

    private void OnTriggerEnter(Collider other)
    {
        CheckBall(other.gameObject);
    }

    private void CheckBall(GameObject obj)
    {
        if (dead) return;
        if (!obj.CompareTag("PlayerBall")) return;

        PlayerBall ball = obj.GetComponent<PlayerBall>();
        int damage = (ball != null) ? ball.damage : 1;

        targetHP -= damage;
        OnEnemyHit?.Invoke(damage);
        Debug.Log($"Hit: {damage} dmg. HP remaining: {targetHP}");

        if (targetHP <= 0)
        {
            dead = true;
            GameOverUI.EnemiesDefeated++;
            OnEnemyKilled?.Invoke();
            Destroy(gameObject);
        }
    }
}