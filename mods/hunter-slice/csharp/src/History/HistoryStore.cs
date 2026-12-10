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
static class HistoryStore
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
                    catch (Exception e) when (e is JsonException or NotSupportedException)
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
                record.Spark = Spark(ReadDetail(File.ReadAllText(DetailPath(record.Id))).Timelines, record.Duration);
                filled = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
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
                    var timelines = ReadDetail(line).Timelines;
                    record.Spark = Spark(timelines, record.Duration);
                    Save(record, new HuntDetail { Timelines = timelines });
                    count++;
                }
                catch (Exception e) when (e is JsonException or NotSupportedException)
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

    public static void Record(HuntSession session, double end)
    {
        var quest = session.Quest;
        var view = session.View;
        var all = new List<MeterPlayer>(view.Players);
        all.AddRange(session.Departed);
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
                Dps = Math.Round(stints == null ? p.Dps : p.Damage / Math.Max(1, present), 2),
                Stints = stints,
                JoinedAt = Math.Round(p.JoinedAt, 2),
                FirstHitAt = p.FirstHitAt >= 0 ? Math.Round(p.FirstHitAt, 2) : -1,
                Attack = Round1(p.Member?.RawAttack),
                Element = Round1(p.Member?.ElementalAttack),
                Affinity = Round1(p.Member?.Affinity),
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
            Duration = Math.Round(view.TimeElapsed, 2),
            Deaths = quest.Deaths,
            MaxDeaths = quest.MaxDeaths,
            Players = players,
            Spark = Spark(timelines, view.TimeElapsed),
        };
        var combat = session.Combat != null && Config.TrackCombat ? session.Combat.Finish(end) : null;
        Save(record, new HuntDetail { Timelines = timelines, Combat = combat });
        Log.Debug("hunt saved: quest " + quest.Id + " " + quest.Status);
    }

    static double? Round1(double? value) => value is double v ? Math.Round(v, 1) : null;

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
                detail = ReadDetail(File.ReadAllText(DetailPath(record.Id)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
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
        for (int i = 0; i < SparkPoints; i++) spark[i] = MathF.Round(spark[i]);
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
            points.Add((float)Math.Round(timeline[i].Time, 1));
            points.Add(timeline[i].Damage);
        }
        if (timeline.Count > 0 && (timeline.Count - 1) % step != 0)
        {
            points.Add((float)Math.Round(timeline[^1].Time, 1));
            points.Add(timeline[^1].Damage);
        }
        return [.. points];
    }

    static HuntDetail ReadDetail(string json)
    {
        var file = JsonSerializer.Deserialize(json, HistoryJson.Default.HuntDetailFile) ?? new HuntDetailFile();
        return new HuntDetail { Timelines = Array.ConvertAll(file.Players, p => p.Timeline ?? []), Combat = file.Combat };
    }

    static string SerializeDetail(HuntDetail detail) => JsonSerializer.Serialize(new HuntDetailFile
    {
        Players = Array.ConvertAll(detail.Timelines, t => new PlayerTimeline { Timeline = t }),
        Combat = detail.Combat,
    }, HistoryJson.Default.HuntDetailFile);

    static string SerializeSummary(HuntRecord record) => JsonSerializer.Serialize(record, HistoryJson.Default.HuntRecord);

    static HuntRecord ParseSummary(string line) =>
        JsonSerializer.Deserialize(line, HistoryJson.Default.HuntRecord) ?? throw new JsonException("empty line");
}
