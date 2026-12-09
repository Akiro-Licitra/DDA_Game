using UnityEngine;

/// <summary>
/// Added to pellets by EnemyShooter (or put it on the prefab yourself).
///  - Hits the player        -> PlayerHealth.TakeDamage(damage), pellet destroyed
///  - Hits a player ball     -> nothing; they bounce off each other (neither destroyed)
///  - Hits enemies/pellets   -> ignored
///  - Hits anything solid    -> pellet destroyed
/// Works whether the pellet collider is a trigger or not.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class EnemyPellet : MonoBehaviour
{
    public int  damage = 1;
    private bool consumed = false;

    void Awake()
    {
        // Pellets are fast and small; without this they can tunnel through balls.
        var rb = GetComponent<Rigidbody>();
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
    }

    /// <summary>Called by EnemyShooter right after Instantiate.</summary>
    public void Init(int dmg)
    {
        damage = dmg;

        // Don't let pellets physically bounce off the enemies that fire them.
        var myCols = GetComponentsInChildren<Collider>();
        foreach (var enemy in FindObjectsByType<EnemyAI>(FindObjectsSortMode.None))
            foreach (var ec in enemy.GetComponentsInChildren<Collider>())
                foreach (var mc in myCols)
                    Physics.IgnoreCollision(mc, ec);
    }

    void OnCollisionEnter(Collision c) => HandleHit(c.collider);
    void OnTriggerEnter(Collider other) => HandleHit(other);

    private void HandleHit(Collider other)
    {
        if (consumed) return;

        // Ignore enemies and other pellets
        if (other.GetComponentInParent<EnemyAI>()     != null) return;
        if (other.GetComponentInParent<EnemyPellet>() != null) return;

        // Player ball: let physics bounce them apart, destroy nothing
        if (other.GetComponentInParent<PlayerBall>() != null || other.CompareTag("PlayerBall"))
            return;

        // Player takes damage
        PlayerHealth hp = other.GetComponentInParent<PlayerHealth>();
        if (hp != null)
        {
            hp.TakeDamage(damage);
            Consume();
            return;
        }

        // Walls, floor, props. Triggers (zones etc.) are ignored.
        if (other.isTrigger) return;
        Consume();
    }

    private void Consume()
    {
        consumed = true;
        Destroy(gameObject);
    }
}
