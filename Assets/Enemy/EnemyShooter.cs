using UnityEngine;

/// <summary>
/// Attach alongside EnemyAI. Fires pellets at the player.
/// Pellet fire rate / speed are driven by the DDA modifiers in EEGStressManager:
///   Harder (user unfocused):  RapidFire (x2 rate), FastProjectile (x2 speed, purple glow)
///   Easier (user over-focused): SlowFire (x0.5 rate), SlowProjectile (x0.5 speed, cyan glow)
/// Pellets get an EnemyPellet component (added automatically) that damages the player
/// and is blocked by player balls.
/// </summary>
public class EnemyShooter : MonoBehaviour
{
    [Header("Prefab")]
    [Tooltip("Small sphere/capsule prefab — needs Rigidbody, Collider, GlowEffect, tag EnemyPellet")]
    public GameObject pelletPrefab;

    [Header("Firing parameters")]
    public float baseFireRate    = 2.5f;   // seconds between shots
    public float shootRange      = 20f;
    public float basePelletSpeed = 18f;
    public int   pelletDamage    = 1;      // player has 6 HP

    [Header("Harder modifiers")]
    public float rapidFireMultiplier      = 2.0f;
    public float fastProjectileMultiplier = 2.0f;

    [Header("Easier modifiers")]
    public float slowFireMultiplier       = 0.5f;
    public float slowProjectileMultiplier = 0.5f;

    [Header("Glow colors")]
    public Color fastProjectileGlowColor = new Color(0.7f, 0.1f, 1f, 1f);   // purple
    public Color slowProjectileGlowColor = new Color(0.1f, 0.8f, 1f, 1f);   // cyan

    [Header("Spawn offset")]
    public float muzzleOffset = 1.2f;

    private Transform player;
    private EnemyAI   enemyAI;
    private float     fireCooldown = 0f;

    void Start()
    {
        enemyAI = GetComponent<EnemyAI>();
        if (enemyAI != null && enemyAI.player != null)
            player = enemyAI.player;
        else
        {
            var go = GameObject.FindGameObjectWithTag("Player");
            if (go != null) player = go.transform;
        }
    }

    void Update()
    {
        if (player == null || pelletPrefab == null) return;
        if (enemyAI != null && enemyAI.IsKnockedback) return;

        fireCooldown -= Time.deltaTime;

        if (Vector3.Distance(transform.position, player.position) > shootRange) return;

        if (fireCooldown <= 0f)
        {
            Shoot();
            fireCooldown = ComputeFireInterval();
        }
    }

    private float ComputeFireInterval()
    {
        float rate = 1f;
        var m = EEGStressManager.Instance;
        if (m != null)
        {
            if (m.RapidFireActive) rate *= rapidFireMultiplier;
            if (m.SlowFireActive)  rate *= slowFireMultiplier;
        }
        return baseFireRate / rate;
    }

    private float ComputePelletSpeed()
    {
        float speed = basePelletSpeed;
        var m = EEGStressManager.Instance;
        if (m != null)
        {
            if (m.FastProjectileActive) speed *= fastProjectileMultiplier;
            if (m.SlowProjectileActive) speed *= slowProjectileMultiplier;
        }
        return speed;
    }

    private void Shoot()
    {
        Vector3 toPlayer = (player.position - transform.position).normalized;
        Vector3 spawnPos = transform.position + toPlayer * muzzleOffset + Vector3.up * 0.5f;

        GameObject pellet = Instantiate(pelletPrefab, spawnPos, Quaternion.LookRotation(toPlayer));

        // Damage + ball-blocking behaviour (added here if the prefab doesn't have it)
        EnemyPellet ep = pellet.GetComponent<EnemyPellet>();
        if (ep == null) ep = pellet.AddComponent<EnemyPellet>();
        ep.Init(pelletDamage);

        Rigidbody pelletRb = pellet.GetComponent<Rigidbody>();
        if (pelletRb != null)
        {
            pelletRb.linearVelocity = toPlayer * ComputePelletSpeed();
            pelletRb.useGravity     = false;
        }

        // Pellet glow reflects the active projectile modifier
        var m = EEGStressManager.Instance;
        if (m != null)
        {
            GlowEffect pelletGlow = pellet.GetComponent<GlowEffect>();
            if (pelletGlow != null)
            {
                if      (m.FastProjectileActive) pelletGlow.SetGlow(true, fastProjectileGlowColor);
                else if (m.SlowProjectileActive) pelletGlow.SetGlow(true, slowProjectileGlowColor);
            }
        }

        Destroy(pellet, 6f);
    }
}