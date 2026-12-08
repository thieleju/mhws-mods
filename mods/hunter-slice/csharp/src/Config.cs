using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HunterSlice;

static class Config
{
    public static bool Enabled = true;
    public static double ScanInterval = 0.1;
    public static string DpsStrategy = "RelativeToJoin";
    public static string PlotStrategy = "DamagePerSecond";
    public static double PlotSamplingSeconds = 10;
    public static bool DiscardOldPlots;
    public static double PlotWindowSeconds = 10;
    public static string MapOverride = "";
    public static long MapReload;

    static DateTime s_lastWrite = DateTime.MinValue;

    public static bool Refresh(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var stamp = File.GetLastWriteTimeUtc(path);
            if (stamp == s_lastWrite) return false;
            string text;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                text = reader.ReadToEnd();
            }
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            Enabled = Bool(root, "enabled", true);
            ScanInterval = Math.Max(0.02, Math.Min(2.0, Number(root, "scan_interval", 0.1)));
            DpsStrategy = Text(root, "dps_strategy", "RelativeToJoin");
            PlotStrategy = Text(root, "plot_strategy", "DamagePerSecond");
            PlotSamplingSeconds = Math.Max(1, Number(root, "plot_sampling_seconds", 10));
            DiscardOldPlots = Bool(root, "discard_old_plots", false);
            PlotWindowSeconds = Math.Max(1, Number(root, "plot_window_seconds", 10));
            MapOverride = Text(root, "map_override", "");
            MapReload = (long)Number(root, "map_reload", 0);
            Log.DebugEnabled = Bool(root, "debug_logs", false);

            var names = new Dictionary<string, string>();
            if (root.TryGetProperty("npc_names", out var npc) && npc.ValueKind == JsonValueKind.Object)
            {
                foreach (var entry in npc.EnumerateObject())
                {
                    if (entry.Value.ValueKind == JsonValueKind.String) names[entry.Name] = entry.Value.GetString();
                }
            }
            Player.NpcNames = names;
            s_lastWrite = stamp;
            return true;
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return false; // being written by the Lua script, try again next time
        }
    }

    static bool Bool(JsonElement root, string key, bool fallback)
    {
        if (!root.TryGetProperty(key, out var value)) return fallback;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => fallback,
        };
    }

    static double Number(JsonElement root, string key, double fallback)
    {
        if (root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number) return value.GetDouble();
        return fallback;
    }

    static string Text(JsonElement root, string key, string fallback)
    {
        if (root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String) return value.GetString();
        return fallback;
    }
}
