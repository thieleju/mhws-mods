using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HunterSlice;

static class Config
{
    public const int Version = 3;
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

    static volatile bool s_dirty;
    static DateTime s_changedAt;

    public static Dictionary<string, string> DefaultNpcNames() => new()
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
            if (File.Exists(path)) JsonSerializer.Deserialize(File.ReadAllText(path), ConfigJson.Default.ConfigFile)?.Apply();
        }
        catch (Exception e) when (e is IOException or JsonException or NotSupportedException or UnauthorizedAccessException)
        {
            Log.Info("config.json could not be read completely, the rest stays at defaults: " + e.Message);
        }
        Log.DebugEnabled = DebugLogs;
    }

    public static void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new ConfigFile(), ConfigJson.Default.ConfigFile));
            File.Move(temp, path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Once("config-save:" + e.Message, "config.json could not be saved: " + e.Message);
            s_dirty = true;
        }
    }

    public static uint ParseColor(string text, uint fallback) =>
        text != null && text.Length == 9 && text[0] == '#'
            && uint.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value)
            ? value : fallback;

    public static string FormatColor(uint color) => "#" + color.ToString("X8", CultureInfo.InvariantCulture);
}

// config.json: every key maps straight onto Config, keys missing in the file keep their defaults
sealed class ConfigFile
{
    int _version;
    int? _width;
    float? _backgroundOpacity;

    public int ConfigVersion { get => Config.Version; set => _version = value; }
    public bool Enabled { get => Config.Enabled; set => Config.Enabled = value; }
    public bool ShowOverlay { get => Config.ShowOverlay; set => Config.ShowOverlay = value; }
    public bool MoveMode { get => Config.MoveMode; set => Config.MoveMode = value; }
    public int X { get => Config.X; set => Config.X = value; }
    public int Y { get => Config.Y; set => Config.Y = value; }
    public int Width { get => Config.Width; set => _width = value; }
    public float Scale { get => Config.Scale; set => Config.Scale = Math.Clamp(value, 0.5f, 3f); }
    public float TextScale { get => Config.TextScale; set => Config.TextScale = Math.Clamp(value, 0.8f, 1.5f); }
    public float Opacity { get => Config.Opacity; set => Config.Opacity = Math.Clamp(value, 0.1f, 1f); }
    public float BackgroundOpacity { get => Config.BackgroundOpacity; set => _backgroundOpacity = value; }
    public float ScanInterval { get => Config.ScanInterval; set => Config.ScanInterval = Math.Clamp(value, 0.02f, 2f); }
    public bool ShowDps { get => Config.ShowDps; set => Config.ShowDps = value; }
    public bool ShowDamage { get => Config.ShowDamage; set => Config.ShowDamage = value; }
    public bool ShowPlot { get => Config.ShowPlot; set => Config.ShowPlot = value; }
    public bool ShowHr { get => Config.ShowHr; set => Config.ShowHr = value; }
    public bool HighlightSelf { get => Config.HighlightSelf; set => Config.HighlightSelf = value; }
    public bool ShowOnlySelf { get => Config.ShowOnlySelf; set => Config.ShowOnlySelf = value; }
    public bool OnlyInHuntingZone { get => Config.OnlyInHuntingZone; set => Config.OnlyInHuntingZone = value; }
    public bool HideWhenUiOpen { get => Config.HideWhenUiOpen; set => Config.HideWhenUiOpen = value; }
    public bool ShowStatus { get => Config.ShowStatus; set => Config.ShowStatus = value; }
    public bool ShowRawAttack { get => Config.ShowRawAttack; set => Config.ShowRawAttack = value; }
    public bool ShowElementalAttack { get => Config.ShowElementalAttack; set => Config.ShowElementalAttack = value; }
    public bool ShowAffinity { get => Config.ShowAffinity; set => Config.ShowAffinity = value; }
    public string DpsStrategy { get => Config.DpsStrategy; set => Config.DpsStrategy = value ?? Config.DpsStrategy; }
    public string PlotStrategy { get => Config.PlotStrategy; set => Config.PlotStrategy = value ?? Config.PlotStrategy; }
    public int PlotSamplingSeconds { get => Config.PlotSamplingSeconds; set => Config.PlotSamplingSeconds = Math.Max(1, value); }
    public bool DiscardOldPlots { get => Config.DiscardOldPlots; set => Config.DiscardOldPlots = value; }
    public int PlotWindowSeconds { get => Config.PlotWindowSeconds; set => Config.PlotWindowSeconds = Math.Max(1, value); }
    public string MapOverride { get => Config.MapOverride; set => Config.MapOverride = value ?? ""; }
    public bool DebugLogs { get => Config.DebugLogs; set => Config.DebugLogs = value; }
    public bool TrackCombat { get => Config.TrackCombat; set => Config.TrackCombat = value; }
    [JsonPropertyName("history_show_items")] public bool HistoryItems { get => Config.HistoryItems; set => Config.HistoryItems = value; }
    [JsonPropertyName("history_show_songs")] public bool HistorySongs { get => Config.HistorySongs; set => Config.HistorySongs = value; }
    [JsonPropertyName("history_show_skills")] public bool HistorySkills { get => Config.HistorySkills; set => Config.HistorySkills = value; }
    [JsonPropertyName("color_self")] public string ColorSelf { get => Color(0); set => Color(0, value); }
    [JsonPropertyName("color_player_1")] public string ColorPlayer1 { get => Color(1); set => Color(1, value); }
    [JsonPropertyName("color_player_2")] public string ColorPlayer2 { get => Color(2); set => Color(2, value); }
    [JsonPropertyName("color_player_3")] public string ColorPlayer3 { get => Color(3); set => Color(3, value); }
    [JsonPropertyName("color_player_4")] public string ColorPlayer4 { get => Color(4); set => Color(4, value); }
    [JsonPropertyName("color_npc")] public string ColorNpc { get => Color(5); set => Color(5, value); }

    // names from the file win, the built-in ones fill the gaps
    public Dictionary<string, string> NpcNames
    {
        get => Config.NpcNames;
        set
        {
            var names = Config.DefaultNpcNames();
            foreach (var (id, name) in value ?? []) if (name != null) names[id] = name;
            Config.NpcNames = names;
        }
    }

    static string Color(int index) => Config.FormatColor(Config.Colors[index]);

    static void Color(int index, string value) => Config.Colors[index] = Config.ParseColor(value, Config.DefaultColors[index]);

    // width and background opacity changed meaning in config version 2
    public void Apply()
    {
        if (_version < 2) return;
        if (_width is int width) Config.Width = width;
        if (_backgroundOpacity is float opacity) Config.BackgroundOpacity = opacity;
    }
}
