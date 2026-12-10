using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace HunterSlice;

// history/index.jsonl holds one summary line per hunt, history/<id>.json the damage timelines,
// which are only read when a hunt is opened
static class History
{
    const int MaxTimelinePoints = 600;
    const int CachedDetails = 8;

    static readonly object s_lock = new();
    static readonly Dictionary<string, HuntDetail> s_details = [];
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
        bool filled = FillSparks(records);
        lock (s_lock)
        {
            s_records = [.. records];
            if (filled) WriteIndex();
        }
        Migrate(legacyFile);
        s_loaded = true;
    }

    // hunts saved before the list had sparklines
    static bool FillSparks(List<HuntRecord> records)
    {
        bool filled = false;
        foreach (var record in records)
        {
            if (record.Spark != null || record.Id == null) continue;
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(DetailPath(record.Id)));
                var timelines = new List<float[]>();
                foreach (var p in document.RootElement.GetProperty("players").EnumerateArray()) timelines.Add(ReadTimeline(p));
                record.Spark = Spark([.. timelines], record.Duration);
                filled = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
                or KeyNotFoundException or FormatException)
            {
                record.Spark = [];
            }
        }
        return filled;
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
                    record.Spark = Spark([.. timelines], record.Duration);
                    Save(record, new HuntDetail { Timelines = [.. timelines] });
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

    public static void Record(Quest quest, MeterView view, List<MeterPlayer> departed, CombatStats combat)
    {
        var all = new List<MeterPlayer>(view.Players);
        all.AddRange(departed);
        long total = 0;
        foreach (var player in all) total += Math.Max(0, player.Damage);
        if (total <= 0 || s_dir == null) return;

        var players = new HuntPlayer[all.Count];
        var timelines = new float[players.Length][];
        var usedColors = new HashSet<int>();
        for (int i = 0; i < players.Length; i++)
        {
            var p = all[i];
            var stints = Stints(p, view.TimeElapsed, out double present);
            players[i] = new HuntPlayer
            {
                Name = p.Name,
                HunterRank = p.HunterRank,
                Weapon = p.Weapon,
                IsUser = p.IsUser,
                IsNpc = p.IsNpc,
                ColorIndex = FreeColor(p, usedColors),
                Damage = p.Damage,
                Dps = stints == null ? p.Dps : p.Damage / Math.Max(1, present),
                Stints = stints,
                JoinedAt = Math.Round(p.JoinedAt, 2),
                FirstHitAt = p.FirstHitAt >= 0 ? Math.Round(p.FirstHitAt, 2) : -1,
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
            QuestName = quest.Title,
            Target = string.IsNullOrEmpty(quest.Target) ? null : quest.Target,
            Stage = string.IsNullOrEmpty(quest.Stage) ? null : quest.Stage,
            Status = quest.Status,
            Duration = view.TimeElapsed,
            Deaths = quest.Deaths,
            MaxDeaths = quest.MaxDeaths,
            Players = players,
            Spark = Spark(timelines, view.TimeElapsed),
        };
        Save(record, new HuntDetail { Timelines = timelines, Combat = combat });
        Log.Debug("hunt saved: quest " + quest.Id + " " + quest.Status);
    }

    // join and leave times, null when the hunter was there for the whole quest
    static float[] Stints(MeterPlayer p, double end, out double present)
    {
        present = 0;
        var flat = new List<float>();
        foreach (var (join, leave) in p.Stints)
        {
            present += (leave < 0 ? end : leave) - join;
            flat.Add((float)Math.Round(join, 1));
            flat.Add(leave < 0 ? -1 : (float)Math.Round(leave, 1));
        }
        bool whole = p.Stints.Count == 0 || (p.Stints.Count == 1 && p.Stints[0].Join <= JoinGraceSeconds && p.Stints[0].Leave < 0);
        return whole ? null : [.. flat];
    }

    public const double JoinGraceSeconds = 15; // hunters still loading into the quest count as there from the start

    // a hunter who took over a slot of someone who left gets another color, as long as one is free
    static int FreeColor(MeterPlayer p, HashSet<int> used)
    {
        int color = p.ColorIndex;
        if (!p.IsUser && !p.IsNpc && used.Contains(color))
        {
            for (int c = 1; c <= 4; c++)
            {
                if (used.Contains(c)) continue;
                color = c;
                break;
            }
        }
        used.Add(color);
        return color;
    }

    static void Save(HuntRecord record, HuntDetail detail)
    {
        lock (s_lock)
        {
            try
            {
                Directory.CreateDirectory(s_dir);
                File.WriteAllText(DetailPath(record.Id), SerializeDetail(detail));
                File.AppendAllText(s_index, SerializeSummary(record) + "\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Info("hunt could not be saved: " + e.Message);
            }
            s_details[record.Id] = detail;
            Remember(record.Id);
            s_records = [.. s_records, record];
        }
    }

    public static void Delete(HuntRecord record)
    {
        lock (s_lock)
        {
            s_records = Array.FindAll(s_records, r => r != record);
            s_details.Remove(record.Id);
        }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            lock (s_lock)
            {
                try
                {
                    File.Delete(DetailPath(record.Id));
                    WriteIndex();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Log.Info("hunt history could not be written: " + e.Message);
                }
            }
        });
    }

    static void WriteIndex()
    {
        try
        {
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

    // null while being read in the background
    public static HuntDetail Detail(HuntRecord record)
    {
        lock (s_lock)
        {
            if (s_details.TryGetValue(record.Id, out var detail)) return detail;
            if (!s_loading.Add(record.Id)) return null;
        }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var detail = new HuntDetail();
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(DetailPath(record.Id)));
                var list = new List<float[]>();
                foreach (var p in document.RootElement.GetProperty("players").EnumerateArray()) list.Add(ReadTimeline(p));
                detail.Timelines = [.. list];
                if (document.RootElement.TryGetProperty("combat", out var combat)) detail.Combat = ParseCombat(combat);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
                or KeyNotFoundException or FormatException)
            {
                Log.Info("details of hunt " + record.Id + " could not be read: " + e.Message);
                detail = new HuntDetail();
            }
            lock (s_lock)
            {
                s_loading.Remove(record.Id);
                s_details[record.Id] = detail;
                Remember(record.Id);
            }
        });
        return null;
    }

    static void Remember(string id)
    {
        s_cacheOrder.Remove(id);
        s_cacheOrder.Add(id);
        while (s_cacheOrder.Count > CachedDetails)
        {
            s_details.Remove(s_cacheOrder[0]);
            s_cacheOrder.RemoveAt(0);
        }
    }

    static string DetailPath(string id) => Path.Combine(s_dir, id + ".json");

    static string NewId(DateTimeOffset ended) =>
        ended.UtcDateTime.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" +
        Random.Shared.Next(0x10000).ToString("x4", CultureInfo.InvariantCulture);

    const int SparkPoints = 24;

    // team damage per slice of the quest, drawn as the list row's sparkline
    static float[] Spark(float[][] timelines, double duration)
    {
        if (duration <= 0) return null;
        var spark = new float[SparkPoints];
        foreach (var timeline in timelines)
        {
            float previous = DamageAt(timeline, 0);
            for (int i = 0; i < SparkPoints; i++)
            {
                float current = DamageAt(timeline, duration * (i + 1) / SparkPoints);
                spark[i] += Math.Max(0, current - previous);
                previous = current;
            }
        }
        return spark;
    }

    static float DamageAt(float[] timeline, double time)
    {
        float damage = 0;
        for (int i = 0; i + 1 < timeline.Length && timeline[i] <= time; i += 2) damage = timeline[i + 1];
        return damage;
    }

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

    static string SerializeDetail(HuntDetail detail) => Write(w =>
    {
        w.WriteStartObject();
        w.WriteStartArray("players");
        foreach (var timeline in detail.Timelines)
        {
            w.WriteStartObject();
            w.WriteStartArray("timeline");
            foreach (float value in timeline) w.WriteNumberValue(Math.Round(value, 1));
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        if (detail.Combat is CombatStats c)
        {
            w.WriteStartObject("combat");
            w.WriteNumber("hits", c.Hits);
            w.WriteNumber("physical", Math.Round(c.Physical));
            w.WriteNumber("element", Math.Round(c.Element));
            w.WriteNumber("fixed", Math.Round(c.Fixed));
            w.WriteNumber("biggest", Math.Round(c.Biggest));
            w.WriteStartArray("motions");
            foreach (var m in c.Motions)
            {
                w.WriteStartObject();
                if (m.Kind != MotionKind.Action) w.WriteNumber("kind", (int)m.Kind);
                w.WriteNumber("guide", m.Guide);
                w.WriteString("type", m.Type ?? "");
                if (m.SubGuide != -1)
                {
                    w.WriteNumber("sub_guide", m.SubGuide);
                    w.WriteString("sub_type", m.SubType ?? "");
                }
                if (m.Weapon >= 0) w.WriteNumber("weapon", m.Weapon);
                if (m.Item > 0)
                {
                    w.WriteNumber("item", m.Item);
                    w.WriteNumber("role", (int)m.Role);
                }
                w.WriteNumber("hits", m.Hits);
                w.WriteNumber("damage", Math.Round(m.Damage));
                w.WriteNumber("max", Math.Round(m.Max));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("buffs");
            foreach (var b in c.Buffs)
            {
                w.WriteStartObject();
                w.WriteString("id", b.Id);
                w.WriteString("name", b.Name);
                w.WriteString("group", b.Group);
                w.WriteStartArray("segments");
                foreach (float t in b.Segments) w.WriteNumberValue(t);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndObject();
    });

    static CombatStats ParseCombat(JsonElement c)
    {
        var stats = new CombatStats
        {
            Hits = c.GetProperty("hits").GetInt32(),
            Physical = c.GetProperty("physical").GetDouble(),
            Element = c.GetProperty("element").GetDouble(),
            Fixed = c.GetProperty("fixed").GetDouble(),
            Biggest = c.GetProperty("biggest").GetDouble(),
        };
        foreach (var m in c.GetProperty("motions").EnumerateArray())
        {
            stats.Motions.Add(new MotionStat
            {
                Kind = m.TryGetProperty("kind", out var kind) ? (MotionKind)kind.GetInt32() : MotionKind.Action,
                Guide = m.GetProperty("guide").GetInt32(),
                Type = m.GetProperty("type").GetString(),
                SubGuide = m.TryGetProperty("sub_guide", out var subGuide) ? subGuide.GetInt32() : -1,
                SubType = m.TryGetProperty("sub_type", out var subType) ? subType.GetString() : null,
                Weapon = m.TryGetProperty("weapon", out var weapon) ? weapon.GetInt32() : -1,
                Item = m.TryGetProperty("item", out var item) ? item.GetInt32() : 0,
                Role = m.TryGetProperty("role", out var role) ? (ItemRole)role.GetInt32() : ItemRole.None,
                Hits = m.GetProperty("hits").GetInt32(),
                Damage = m.GetProperty("damage").GetDouble(),
                Max = m.GetProperty("max").GetDouble(),
            });
        }
        foreach (var b in c.GetProperty("buffs").EnumerateArray())
        {
            stats.Buffs.Add(new BuffStat
            {
                Id = b.GetProperty("id").GetString(),
                Name = b.GetProperty("name").GetString(),
                Group = b.GetProperty("group").GetString(),
                Segments = [.. b.GetProperty("segments").EnumerateArray().Select(t => t.GetSingle())],
            });
        }
        return stats;
    }

    static string SerializeSummary(HuntRecord record) => Write(w =>
    {
        w.WriteStartObject();
        w.WriteString("id", record.Id);
        w.WriteString("ended_at", record.EndedAt.ToString("o", CultureInfo.InvariantCulture));
        w.WriteNumber("quest_id", record.QuestId);
        if (record.QuestName != null) w.WriteString("quest_name", record.QuestName);
        if (record.Target != null) w.WriteString("target", record.Target);
        if (record.Stage != null) w.WriteString("stage", record.Stage);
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
            if (p.JoinedAt.HasValue) w.WriteNumber("joined", p.JoinedAt.Value);
            if (p.FirstHitAt.HasValue) w.WriteNumber("first_hit", p.FirstHitAt.Value);
            if (p.Attack.HasValue) w.WriteNumber("attack", Math.Round(p.Attack.Value, 1));
            if (p.Element.HasValue) w.WriteNumber("element", Math.Round(p.Element.Value, 1));
            if (p.Affinity.HasValue) w.WriteNumber("affinity", Math.Round(p.Affinity.Value, 1));
            if (p.Stints != null)
            {
                w.WriteStartArray("stints");
                foreach (float t in p.Stints) w.WriteNumberValue(t);
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }
        w.WriteEndArray();
        if (record.Spark != null)
        {
            w.WriteStartArray("spark");
            foreach (float v in record.Spark) w.WriteNumberValue(MathF.Round(v));
            w.WriteEndArray();
        }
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
                JoinedAt = p.TryGetProperty("joined", out var joined) ? joined.GetDouble() : null,
                FirstHitAt = p.TryGetProperty("first_hit", out var firstHit) ? firstHit.GetDouble() : null,
                Attack = p.TryGetProperty("attack", out var attack) ? attack.GetDouble() : null,
                Element = p.TryGetProperty("element", out var element) ? element.GetDouble() : null,
                Affinity = p.TryGetProperty("affinity", out var affinity) ? affinity.GetDouble() : null,
                Stints = p.TryGetProperty("stints", out var stints) ? [.. stints.EnumerateArray().Select(t => t.GetSingle())] : null,
            });
        }
        return new HuntRecord
        {
            Id = root.TryGetProperty("id", out var id) ? id.GetString() : null,
            EndedAt = DateTimeOffset.Parse(root.GetProperty("ended_at").GetString(), CultureInfo.InvariantCulture),
            QuestId = root.GetProperty("quest_id").GetInt32(),
            QuestName = root.TryGetProperty("quest_name", out var questName) ? questName.GetString() : null,
            Target = root.TryGetProperty("target", out var target) ? target.GetString() : null,
            Stage = root.TryGetProperty("stage", out var stage) ? stage.GetString() : null,
            Status = root.GetProperty("status").GetString() ?? "",
            Duration = root.GetProperty("duration").GetDouble(),
            Deaths = root.GetProperty("deaths").GetInt32(),
            MaxDeaths = root.GetProperty("max_deaths").GetInt32(),
            Players = [.. players],
            Spark = root.TryGetProperty("spark", out var spark) ? [.. spark.EnumerateArray().Select(v => v.GetSingle())] : null,
        };
    }
}

sealed class HuntDetail
{
    public float[][] Timelines = [];
    public CombatStats Combat; // only the local hunter's, null for older hunts or when recording was off
}

sealed class HuntRecord
{
    public string Id;
    public DateTimeOffset EndedAt;
    public int QuestId;
    public string QuestName; // as the game titled the running quest, null for older hunts
    public string Target; // target monsters and map, null for older hunts
    public string Stage;
    public string Status;
    public double Duration;
    public int Deaths;
    public int MaxDeaths;
    public HuntPlayer[] Players = [];
    public float[] Spark; // null for older hunts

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
    public double Dps; // as saved, for hunts without JoinedAt and FirstHitAt
    public double? JoinedAt, FirstHitAt; // quest seconds, FirstHitAt -1 without damage
    public double? Attack;
    public double? Element;
    public double? Affinity;
    public float[] Stints; // join, leave (-1: until the end) pairs; null: the whole quest
}
