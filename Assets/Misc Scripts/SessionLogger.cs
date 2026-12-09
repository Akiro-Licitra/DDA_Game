using System;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Writes one CSV per play session to  <persistentDataPath>/DDA_Logs/  for comparing DDA methods.
/// Columns: t_seconds, mode, event, value, detail
/// Nothing here is ever shown to the player.
/// </summary>
public static class SessionLogger
{
    private static StreamWriter writer;
    private static object       owner;
    private static float        startTime;
    private static string       mode = "";

    public static string FilePath { get; private set; }

    public static void Begin(object caller, string modeName)
    {
        End(owner);
        try
        {
            string dir = Path.Combine(Application.persistentDataPath, "DDA_Logs");
            Directory.CreateDirectory(dir);
            FilePath = Path.Combine(dir, $"session_{DateTime.Now:yyyyMMdd_HHmmss}_{modeName}.csv");
            writer = new StreamWriter(FilePath, false, new UTF8Encoding(false)) { AutoFlush = true };
            writer.WriteLine("t_seconds,mode,event,value,detail");
            owner     = caller;
            mode      = modeName;
            startTime = Time.time;
            Debug.Log($"[SessionLogger] Logging to {FilePath}");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[SessionLogger] Could not open log file: {e.Message}");
            writer = null;
        }
    }

    public static void Log(string evt, string value = "", string detail = "")
    {
        if (writer == null) return;
        writer.WriteLine($"{Time.time - startTime:F2},{mode},{evt},{Clean(value)},{Clean(detail)}");
    }

    /// <summary>Only the object that began the session can end it (safe across scene reloads).</summary>
    public static void End(object caller)
    {
        if (writer == null || (caller != null && caller != owner)) return;
        writer.Dispose();
        writer = null;
        owner  = null;
    }

    private static string Clean(string s) => (s ?? "").Replace(',', ';').Replace('\n', ' ');
}
