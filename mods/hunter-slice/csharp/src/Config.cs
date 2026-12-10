using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace HunterSlice;

static class Config
{
    const int Version = 3;
    const double SaveDelaySeconds = 0.5;

    public static bool Enabled = true;
    public static bool ShowOverlay = true;
    public static bool MoveMode;
    public const int DefaultX = 0, DefaultY = 400, DefaultWidth = 300, DefaultPlotSeconds = 10;
    public const float DefaultScale = 1, DefaultTextScale = 1.2f, DefaultOpacity = 1, DefaultBackgroundOpacity = 0.8f, DefaultScanInterval = 0.1f;
    public static int X = DefaultX;
    public static int Y = DefaultY;
    public static int Width = DefaultWidth;
    public static float Scale = DefaultScale;
    public static float TextScale = DefaultTextScale;
    public static float Opacity = DefaultOpacity;
    public static float BackgroundOpacity = DefaultBackgroundOpacity;
    public static float ScanInterval = DefaultScanInterval;
    public static bool ShowDps = true;
    public static bool ShowDamage = true;
    public static bool ShowPlot = true;
    public static bool ShowHr = true;
    public static bool HighlightSelf;
    public static bool ShowOnlySelf;
    public static bool OnlyInHuntingZone = true;
    public static bool HideWhenUiOpen;
    public static bool ShowStatus = true;
    public static bool ShowRawAttack = true;
    public static bool ShowElementalAttack = true;
    public static bool ShowAffinity = true;
    public static string DpsStrategy = "RelativeToJoin";
    public static string PlotStrategy = "DamagePerSecond";
    public static int PlotSamplingSeconds = DefaultPlotSeconds;
    public static bool DiscardOldPlots;
    public static int PlotWindowSeconds = DefaultPlotSeconds;
    public static string MapOverride = "";
    public static bool DebugLogs;
    public static bool TrackCombat = true;
    public static bool HistoryItems, HistorySongs, HistorySkills;
    public static Dictionary<string, string> NpcNames = DefaultNpcNames();

    public static readonly uint[] DefaultColors = [0xFFA74FFF, 0xFFF24891, 0xFF50C5B7, 0xFF49CFF5, 0xFFFF8040, 0xFFEBD5FF];
    public static readonly uint[] Colors = (uint[])DefaultColors.Clone();
    static readonly string[] ColorKeys = ["color_self", "color_player_1", "color_player_2", "color_player_3", "color_player_4", "color_npc"];

    static volatile bool s_dirty;
    static DateTime s_changedAt;

    static Dictionary<string, string> DefaultNpcNames() => new()
    {
        ["4"] = "Fabius", ["6"] = "Rosso", ["9"] = "Olivia", ["12"] = "Nadia", ["15"] = "Griffin",
        ["17"] = "Kai", ["25"] = "Mina", ["27"] = "Alessa", ["29"] = "Nightmist",
    };

    public static void MarkChanged()
    {
        s_changedAt = DateTime.UtcNow;
        s_dirty = true;
    }

    public static void SaveIfChanged(string path)
    {
        if (!s_dirty || (DateTime.UtcNow - s_changedAt).TotalSeconds < SaveDelaySeconds) return;
        s_dirty = false;
        Save(path);
    }

    public static void Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            Enabled = Bool(root, "enabled", Enabled);
            ShowOverlay = Bool(root, "show_overlay", ShowOverlay);
            MoveMode = Bool(root, "move_mode", MoveMode);
            X = Int(root, "x", X);
            Y = Int(root, "y", Y);
            Scale = Math.Clamp(Float(root, "scale", Scale), 0.5f, 3f);
            TextScale = Math.Clamp(Float(root, "text_scale", TextScale), 0.8f, 1.5f);
            Opacity = Math.Clamp(Float(root, "opacity", Opacity), 0.1f, 1f);
            if (Int(root, "config_version", 0) >= 2)
            {
                Width = Int(root, "width", Width);
                BackgroundOpacity = Float(root, "background_opacity", BackgroundOpacity);
            }
            ScanInterval = Math.Clamp(Float(root, "scan_interval", ScanInterval), 0.02f, 2f);
            ShowDps = Bool(root, "show_dps", ShowDps);
            ShowDamage = Bool(root, "show_damage", ShowDamage);
            ShowPlot = Bool(root, "show_plot", ShowPlot);
            ShowHr = Bool(root, "show_hr", ShowHr);
            HighlightSelf = Bool(root, "highlight_self", HighlightSelf);
            ShowOnlySelf = Bool(root, "show_only_self", ShowOnlySelf);
            OnlyInHuntingZone = Bool(root, "only_in_hunting_zone", OnlyInHuntingZone);
            HideWhenUiOpen = Bool(root, "hide_when_ui_open", HideWhenUiOpen);
            ShowStatus = Bool(root, "show_status", ShowStatus);
            ShowRawAttack = Bool(root, "show_raw_attack", ShowRawAttack);
            ShowElementalAttack = Bool(root, "show_elemental_attack", ShowElementalAttack);
            ShowAffinity = Bool(root, "show_affinity", ShowAffinity);
            DpsStrategy = Text(root, "dps_strategy", DpsStrategy);
            PlotStrategy = Text(root, "plot_strategy", PlotStrategy);
            PlotSamplingSeconds = Math.Max(1, Int(root, "plot_sampling_seconds", PlotSamplingSeconds));
            DiscardOldPlots = Bool(root, "discard_old_plots", DiscardOldPlots);
            PlotWindowSeconds = Math.Max(1, Int(root, "plot_window_seconds", PlotWindowSeconds));
            MapOverride = Text(root, "map_override", MapOverride);
            DebugLogs = Bool(root, "debug_logs", DebugLogs);
            TrackCombat = Bool(root, "track_combat", TrackCombat);
            HistoryItems = Bool(root, "history_show_items", HistoryItems);
            HistorySongs = Bool(root, "history_show_songs", HistorySongs);
            HistorySkills = Bool(root, "history_show_skills", HistorySkills);
            for (int i = 0; i < Colors.Length; i++) Colors[i] = Color(root, ColorKeys[i], DefaultColors[i]);

            var names = DefaultNpcNames();
            if (root.TryGetProperty("npc_names", out var npc) && npc.ValueKind == JsonValueKind.Object)
            {
                foreach (var entry in npc.EnumerateObject())
                {
                    if (entry.Value.ValueKind == JsonValueKind.String) names[entry.Name] = entry.Value.GetString();
                }
            }
            NpcNames = names;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Info("config.json could not be read, using defaults: " + e.Message);
        }
        Log.DebugEnabled = DebugLogs;
    }

    public static void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteNumber("config_version", Version);
                w.WriteBoolean("enabled", Enabled);
                w.WriteBoolean("show_overlay", ShowOverlay);
                w.WriteBoolean("move_mode", MoveMode);
                w.WriteNumber("x", X);
                w.WriteNumber("y", Y);
                w.WriteNumber("width", Width);
                w.WriteNumber("scale", Math.Round(Scale, 3));
                w.WriteNumber("text_scale", Math.Round(TextScale, 3));
                w.WriteNumber("opacity", Math.Round(Opacity, 3));
                w.WriteNumber("background_opacity", Math.Round(BackgroundOpacity, 3));
                w.WriteNumber("scan_interval", Math.Round(ScanInterval, 3));
                w.WriteBoolean("show_dps", ShowDps);
                w.WriteBoolean("show_damage", ShowDamage);
                w.WriteBoolean("show_plot", ShowPlot);
                w.WriteBoolean("show_hr", ShowHr);
                w.WriteBoolean("highlight_self", HighlightSelf);
                w.WriteBoolean("show_only_self", ShowOnlySelf);
                w.WriteBoolean("only_in_hunting_zone", OnlyInHuntingZone);
                w.WriteBoolean("hide_when_ui_open", HideWhenUiOpen);
                w.WriteBoolean("show_status", ShowStatus);
                w.WriteBoolean("show_raw_attack", ShowRawAttack);
                w.WriteBoolean("show_elemental_attack", ShowElementalAttack);
                w.WriteBoolean("show_affinity", ShowAffinity);
                w.WriteString("dps_strategy", DpsStrategy);
                w.WriteString("plot_strategy", PlotStrategy);
                w.WriteNumber("plot_sampling_seconds", PlotSamplingSeconds);
                w.WriteBoolean("discard_old_plots", DiscardOldPlots);
                w.WriteNumber("plot_window_seconds", PlotWindowSeconds);
                w.WriteString("map_override", MapOverride);
                w.WriteBoolean("debug_logs", DebugLogs);
                w.WriteBoolean("track_combat", TrackCombat);
                w.WriteBoolean("history_show_items", HistoryItems);
                w.WriteBoolean("history_show_songs", HistorySongs);
                w.WriteBoolean("history_show_skills", HistorySkills);
                for (int i = 0; i < Colors.Length; i++) w.WriteString(ColorKeys[i], "#" + Colors[i].ToString("X8", CultureInfo.InvariantCulture));
                w.WriteStartObject("npc_names");
                foreach (var (id, name) in NpcNames) w.WriteString(id, name);
                w.WriteEndObject();
                w.WriteEndObject();
            }
            File.Move(temp, path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Once("config-save:" + e.Message, "config.json could not be saved: " + e.Message);
            s_dirty = true;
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

    static float Float(JsonElement root, string key, float fallback) => (float)Number(root, key, fallback);

    static int Int(JsonElement root, string key, int fallback) => (int)Math.Round(Number(root, key, fallback));

    static string Text(JsonElement root, string key, string fallback)
    {
        if (root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String) return value.GetString();
        return fallback;
    }

    static uint Color(JsonElement root, string key, uint fallback)
    {
        string text = Text(root, key, "");
        return text.Length == 9 && text[0] == '#'
            && uint.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value)
            ? value : fallback;
    }
}
