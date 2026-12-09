using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Adds HealthUI and ModifierToastUI to any scene that has a PlayerHealth and doesn't already have them
/// (including after Restart), so there's nothing to set up. Placing them yourself also works.
/// </summary>
public static class HudBootstrap
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Ensure();   // the first scene
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Ensure();

    private static void Ensure()
    {
        if (Object.FindFirstObjectByType<PlayerHealth>() == null) return;

        bool needHealth = Object.FindFirstObjectByType<HealthUI>()        == null;
        bool needToast  = Object.FindFirstObjectByType<ModifierToastUI>() == null;
        bool needShield = Object.FindFirstObjectByType<ShieldBorderUI>()  == null;
        if (!needHealth && !needToast && !needShield) return;

        var host = new GameObject("HUD (auto)");
        if (needHealth) host.AddComponent<HealthUI>();
        if (needToast)  host.AddComponent<ModifierToastUI>();
        if (needShield) host.AddComponent<ShieldBorderUI>();
    }
}