using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace HunterSlice;

static class Bridge
{
    const int MaxPlotPointsOut = 400;
    const long HeartbeatMs = 1000;

    static int s_writtenPlotVersion = -1;
    static readonly MemoryStream s_buffer = new();
    static byte[] s_lastState = [];
    static long s_lastStateWrite;

    static void WriteAtomic(string path, ReadOnlySpan<byte> data)
    {
        string temp = path + ".tmp";
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(data);
        }
        try
        {
            File.Move(temp, path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the Lua script has the file open right now; the next scan writes again
        }
    }

    static Utf8JsonWriter NewWriter()
    {
        s_buffer.SetLength(0);
        return new Utf8JsonWriter(s_buffer);
    }

    static void Num(Utf8JsonWriter w, string key, double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) value = 0;
        w.WriteNumber(key, value);
    }

    static string Id(ulong id) => id.ToString("X", CultureInfo.InvariantCulture);

    static ReadOnlySpan<byte> BufferBytes => s_buffer.GetBuffer().AsSpan(0, (int)s_buffer.Length);

    // only on changes, plus a heartbeat so Lua can tell that the backend is still running
    public static void WriteState(string path, Backend backend)
    {
        using (var w = NewWriter())
        {
            w.WriteStartObject();
            w.WriteString("status", backend.Status);
            w.WriteString("message", backend.Message ?? "");
            w.WriteString("warning", backend.Warning ?? "");
            w.WriteString("unsupported_version", backend.UnsupportedVersion ?? "");

            w.WriteStartArray("maps");
            foreach (var map in backend.Maps)
            {
                w.WriteStartObject();
                w.WriteString("file", map.File);
                w.WriteString("version", map.VersionText);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteBoolean("in_hunting_zone", Player.InHuntingZone);
            w.WriteBoolean("hud_open", GameState.IsHudOpen);
            w.WriteBoolean("in_quest", GameState.Quest != null);

            var view = Meter.Current;
            w.WriteStartObject("view");
            Num(w, "time_elapsed", Math.Floor(view.TimeElapsed));
            w.WriteNumber("deaths", view.Deaths);
            w.WriteNumber("max_deaths", view.MaxDeaths);
            Num(w, "max_plot_value", view.MaxPlotValue);
            w.WriteNumber("plot_version", Meter.PlotVersion);
            w.WriteStartArray("players");
            foreach (var p in view.Players)
            {
                w.WriteStartObject();
                w.WriteString("id", Id(p.Id));
                w.WriteString("name", p.Name ?? "");
                w.WriteNumber("damage", p.Damage);
                Num(w, "dps", p.Dps);
                Num(w, "percentage", p.Percentage);
                w.WriteBoolean("is_increasing", p.IsIncreasing);
                w.WriteNumber("weapon", p.Weapon);
                w.WriteNumber("hunter_rank", p.HunterRank);
                w.WriteBoolean("is_user", p.IsUser);
                w.WriteBoolean("is_npc", p.IsNpc);
                if (p.ColorSlot == "self" || p.ColorSlot == "npc") w.WriteString("color_slot", p.ColorSlot);
                else w.WriteNumber("color_slot", int.Parse(p.ColorSlot, CultureInfo.InvariantCulture));
                var m = p.Member;
                if (m?.Affinity is float affinity && float.IsFinite(affinity)) Num(w, "affinity", affinity);
                if (m?.RawAttack is float raw && float.IsFinite(raw)) Num(w, "raw_attack", raw);
                if (m?.ElementalAttack is double element && double.IsFinite(element)) Num(w, "elemental_attack", element);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndObject();
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var body = BufferBytes;
        if (body.SequenceEqual(s_lastState) && now - s_lastStateWrite < HeartbeatMs) return;
        s_lastState = body.ToArray();
        s_lastStateWrite = now;

        byte[] stamp = Encoding.UTF8.GetBytes("{\"written\":" + now.ToString(CultureInfo.InvariantCulture) + ",");
        var file = new byte[stamp.Length + body.Length - 1];
        stamp.CopyTo(file, 0);
        body[1..].CopyTo(file.AsSpan(stamp.Length));
        WriteAtomic(path, file);
    }

    public static void WriteDebug(string path, Backend backend)
    {
        using (var w = NewWriter())
        {
            w.WriteStartArray();
            foreach (var (text, level) in backend.DebugLines())
            {
                w.WriteStartArray();
                w.WriteStringValue(text);
                w.WriteNumberValue(level);
                w.WriteEndArray();
            }
            w.WriteEndArray();
        }
        WriteAtomic(path, BufferBytes);
    }

    public static void WritePlots(string path)
    {
        if (Meter.PlotVersion == s_writtenPlotVersion) return;
        var view = Meter.Current;
        using (var w = NewWriter())
        {
            w.WriteStartObject();
            w.WriteNumber("version", Meter.PlotVersion);
            w.WriteStartObject("plots");
            foreach (var p in view.Players)
            {
                w.WriteStartArray(Id(p.Id));
                int count = p.PlotX.Count;
                if (count > 0)
                {
                    double first = p.PlotX[0], span = p.PlotX[count - 1] - first;
                    double bin = span > 0 ? span / MaxPlotPointsOut : double.PositiveInfinity;
                    double next = double.NegativeInfinity;
                    for (int i = 0; i < count; i++)
                    {
                        double x = p.PlotX[i];
                        if (x < next && i != count - 1) continue;
                        next = x + bin;
                        double y = p.PlotY[i];
                        w.WriteNumberValue(Math.Round(x, 3));
                        w.WriteNumberValue(double.IsFinite(y) ? Math.Round(y, 3) : 0);
                    }
                }
                w.WriteEndArray();
            }
            w.WriteEndObject();
            w.WriteEndObject();
        }
        WriteAtomic(path, BufferBytes);
        s_writtenPlotVersion = Meter.PlotVersion;
    }

    public static void ForcePlotWrite() => s_writtenPlotVersion = -1;
}
