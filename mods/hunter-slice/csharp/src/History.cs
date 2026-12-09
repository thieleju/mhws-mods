using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace HunterSlice;

// history/index.jsonl holds one summary line per hunt, history/<id>.json the damage timelines,
// which are only read when a hunt is opened
static class History
{
    const int MaxTimelinePoints = 600;
    const int CachedTimelines = 8;

    static readonly object s_lock = new();
    static readonly Dictionary<string, float[][]> s_timelines = [];
    static readonly HashSet<string> s_loading = [];
    static readonly List<string> s_cacheOrder = [];
    static volatile HuntRecord[] s_records = [];
    static volatile bool s_loaded;
    static string s_dir;
    static string s_index;

    public static HuntRecord[] Records => s_records;
    public static bool Loaded => s_loaded;

    // called on the scan thread
    public static void Load(string dir, string legacyFile)
    {
        s_dir = dir;
        s_index = Path.Combine(dir, "index.jsonl");
        var records = new List<HuntRecord>();
        try
        {
            if (File.Exists(s_index))
            {
                foreach (string line in File.ReadLines(s_index))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        records.Add(ParseSummary(line));
                    }
                    catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or KeyNotFoundException)
                    {
                        Log.Info("skipped a broken line in history/index.jsonl: " + e.Message);
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Info("hunt history could not be read: " + e.Message);
        }
        lock (s_lock) s_records = [.. records];
        Migrate(legacyFile);
        s_loaded = true;
    }

    // history.jsonl of the first version stored everything in one file
    static void Migrate(string legacyFile)
    {
        if (!File.Exists(legacyFile)) return;
        try
        {
            int count = 0;
            foreach (string line in File.ReadLines(legacyFile))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var record = ParseSummary(line);
                    record.Id = NewId(record.EndedAt);
                    using var document = JsonDocument.Parse(line);
                    var timelines = new List<float[]>();
                    foreach (var p in document.RootElement.GetProperty("players").EnumerateArray()) timelines.Add(ReadTimeline(p));
                    Save(record, [.. timelines]);
                    count++;
                }
                catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or KeyNotFoundException)
                {
                    Log.Info("skipped a broken line in history.jsonl: " + e.Message);
                }
            }
            File.Move(legacyFile, legacyFile + ".migrated", true);
            Log.Info("moved " + count + " hunts from history.jsonl to history/");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Info("history.jsonl could not be migrated: " + e.Message);
        }
    }

    public static void Record(Quest quest, MeterView view)
    {
        long total = 0;
        foreach (var player in view.Players) total += Math.Max(0, player.Damage);
        if (total <= 0 || s_dir == null) return;

        var players = new HuntPlayer[view.Players.Count];
        var timelines = new float[players.Length][];
        for (int i = 0; i < players.Length; i++)
        {
            var p = view.Players[i];
            players[i] = new HuntPlayer
            {
                Name = p.Name,
                HunterRank = p.HunterRank,
                Weapon = p.Weapon,
                IsUser = p.IsUser,
                IsNpc = p.IsNpc,
                ColorIndex = p.ColorIndex,
                Damage = p.Damage,
                Dps = p.Dps,
                Attack = p.Member?.RawAttack,
                Element = p.Member?.ElementalAttack,
                Affinity = p.Member?.Affinity,
            };
            timelines[i] = Thin(p.Timeline, MaxTimelinePoints);
        }
        var ended = DateTimeOffset.Now;
        var record = new HuntRecord
        {
            Id = NewId(ended),
            EndedAt = ended,
            QuestId = quest.Id,
            Status = quest.Status,
            Duration = view.TimeElapsed,
            Deaths = quest.Deaths,
            MaxDeaths = quest.MaxDeaths,
            Players = players,
        };
        Save(record, timelines);
        Log.Debug("hunt saved: quest " + quest.Id + " " + quest.Status);
    }

    static void Save(HuntRecord record, float[][] timelines)
    {
        lock (s_lock)
        {
            try
            {
                Directory.CreateDirectory(s_dir);
                File.WriteAllText(DetailPath(record.Id), SerializeTimelines(timelines));
                File.AppendAllText(s_index, SerializeSummary(record) + "\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Info("hunt could not be saved: " + e.Message);
            }
            s_timelines[record.Id] = timelines;
            Remember(record.Id);
            s_records = [.. s_records, record];
        }
    }

    public static void Delete(HuntRecord record)
    {
        lock (s_lock)
        {
            s_records = Array.FindAll(s_records, r => r != record);
            s_timelines.Remove(record.Id);
        }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            lock (s_lock)
            {
                try
                {
                    File.Delete(DetailPath(record.Id));
                    var text = new StringBuilder();
                    foreach (var r in s_records) text.Append(SerializeSummary(r)).Append('\n');
                    string temp = s_index + ".tmp";
                    File.WriteAllText(temp, text.ToString());
                    File.Move(temp, s_index, true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Log.Info("hunt history could not be written: " + e.Message);
                }
            }
        });
    }

    // timelines per player in the record's player order, null while being read in the background
    public static float[][] Timelines(HuntRecord record)
    {
        lock (s_lock)
        {
            if (s_timelines.TryGetValue(record.Id, out var timelines)) return timelines;
            if (!s_loading.Add(record.Id)) return null;
        }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            float[][] timelines;
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(DetailPath(record.Id)));
                var list = new List<float[]>();
                foreach (var p in document.RootElement.GetProperty("players").EnumerateArray()) list.Add(ReadTimeline(p));
                timelines = [.. list];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
                or KeyNotFoundException or FormatException)
            {
                Log.Info("timeline of hunt " + record.Id + " could not be read: " + e.Message);
                timelines = [];
            }
            lock (s_lock)
            {
                s_loading.Remove(record.Id);
                s_timelines[record.Id] = timelines;
                Remember(record.Id);
            }
        });
        return null;
    }

    static void Remember(string id)
    {
        s_cacheOrder.Remove(id);
        s_cacheOrder.Add(id);
        while (s_cacheOrder.Count > CachedTimelines)
        {
            s_timelines.Remove(s_cacheOrder[0]);
            s_cacheOrder.RemoveAt(0);
        }
    }

    static string DetailPath(string id) => Path.Combine(s_dir, id + ".json");

    static string NewId(DateTimeOffset ended) =>
        ended.UtcDateTime.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" +
        Random.Shared.Next(0x10000).ToString("x4", CultureInfo.InvariantCulture);

    static float[] Thin(List<(double Time, int Damage)> timeline, int max)
    {
        int step = Math.Max(1, (timeline.Count + max - 1) / max);
        var points = new List<float>();
        for (int i = 0; i < timeline.Count; i += step)
        {
            points.Add((float)timeline[i].Time);
            points.Add(timeline[i].Damage);
        }
        if (timeline.Count > 0 && (timeline.Count - 1) % step != 0)
        {
            points.Add((float)timeline[^1].Time);
            points.Add(timeline[^1].Damage);
        }
        return [.. points];
    }

    static float[] ReadTimeline(JsonElement player)
    {
        var points = new List<float>();
        if (player.TryGetProperty("timeline", out var timeline))
        {
            foreach (var point in timeline.EnumerateArray()) points.Add(point.GetSingle());
        }
        return [.. points];
    }

    static string Write(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream)) write(w);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    static string SerializeTimelines(float[][] timelines) => Write(w =>
    {
        w.WriteStartObject();
        w.WriteStartArray("players");
        foreach (var timeline in timelines)
        {
            w.WriteStartObject();
            w.WriteStartArray("timeline");
            foreach (float value in timeline) w.WriteNumberValue(Math.Round(value, 1));
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    });

    static string SerializeSummary(HuntRecord record) => Write(w =>
    {
        w.WriteStartObject();
        w.WriteString("id", record.Id);
        w.WriteString("ended_at", record.EndedAt.ToString("o", CultureInfo.InvariantCulture));
        w.WriteNumber("quest_id", record.QuestId);
        w.WriteString("status", record.Status);
        w.WriteNumber("duration", Math.Round(record.Duration, 2));
        w.WriteNumber("deaths", record.Deaths);
        w.WriteNumber("max_deaths", record.MaxDeaths);
        w.WriteStartArray("players");
        foreach (var p in record.Players)
        {
            w.WriteStartObject();
            w.WriteString("name", p.Name);
            w.WriteNumber("hr", p.HunterRank);
            w.WriteNumber("weapon", p.Weapon);
            w.WriteBoolean("user", p.IsUser);
            w.WriteBoolean("npc", p.IsNpc);
            w.WriteNumber("color", p.ColorIndex);
            w.WriteNumber("damage", p.Damage);
            w.WriteNumber("dps", Math.Round(p.Dps, 2));
            if (p.Attack.HasValue) w.WriteNumber("attack", Math.Round(p.Attack.Value, 1));
            if (p.Element.HasValue) w.WriteNumber("element", Math.Round(p.Element.Value, 1));
            if (p.Affinity.HasValue) w.WriteNumber("affinity", Math.Round(p.Affinity.Value, 1));
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    });

    static HuntRecord ParseSummary(string line)
    {
        using var document = JsonDocument.Parse(line);
        var root = document.RootElement;
        var players = new List<HuntPlayer>();
        foreach (var p in root.GetProperty("players").EnumerateArray())
        {
            players.Add(new HuntPlayer
            {
                Name = p.GetProperty("name").GetString() ?? "",
                HunterRank = p.GetProperty("hr").GetInt32(),
                Weapon = p.GetProperty("weapon").GetInt32(),
                IsUser = p.GetProperty("user").GetBoolean(),
                IsNpc = p.GetProperty("npc").GetBoolean(),
                ColorIndex = p.GetProperty("color").GetInt32(),
                Damage = p.GetProperty("damage").GetInt32(),
                Dps = p.GetProperty("dps").GetDouble(),
                Attack = p.TryGetProperty("attack", out var attack) ? attack.GetDouble() : null,
                Element = p.TryGetProperty("element", out var element) ? element.GetDouble() : null,
                Affinity = p.TryGetProperty("affinity", out var affinity) ? affinity.GetDouble() : null,
            });
        }
        return new HuntRecord
        {
            Id = root.TryGetProperty("id", out var id) ? id.GetString() : null,
            EndedAt = DateTimeOffset.Parse(root.GetProperty("ended_at").GetString(), CultureInfo.InvariantCulture),
            QuestId = root.GetProperty("quest_id").GetInt32(),
            Status = root.GetProperty("status").GetString() ?? "",
            Duration = root.GetProperty("duration").GetDouble(),
            Deaths = root.GetProperty("deaths").GetInt32(),
            MaxDeaths = root.GetProperty("max_deaths").GetInt32(),
            Players = [.. players],
        };
    }
}

sealed class HuntRecord
{
    public string Id;
    public DateTimeOffset EndedAt;
    public int QuestId;
    public string Status;
    public double Duration;
    public int Deaths;
    public int MaxDeaths;
    public HuntPlayer[] Players = [];

    public long TotalDamage
    {
        get
        {
            long total = 0;
            foreach (var p in Players) total += Math.Max(0, p.Damage);
            return total;
        }
    }
}

sealed class HuntPlayer
{
    public string Name;
    public int HunterRank;
    public int Weapon;
    public bool IsUser;
    public bool IsNpc;
    public int ColorIndex;
    public int Damage;
    public double Dps;
    public double? Attack;
    public double? Element;
    public double? Affinity;
}
