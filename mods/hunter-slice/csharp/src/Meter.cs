using System;
using System.Collections.Generic;
using System.Globalization;

namespace HunterSlice;

static class Meter
{
    const int MaxPlotPoints = 20000;
    const double RejoinMergeSeconds = 10; // shorter absences (loading screens, party glitches) are not a leave

    static readonly Dictionary<ulong, MeterPlayer> s_members = [];
    static readonly List<MeterPlayer> s_departed = []; // left the running quest, kept for the hunt history
    static bool s_addingParty;
    static MeterView s_view = NewView();
    static MeterView s_snapshot;
    static int s_windowSecondsCount;

    public static int PlotVersion;

    // the finished quest stays on screen until the hunter is back in a hub, a new quest starts or a free hunt deals damage
    public static bool ShowingResult => s_snapshot != null && !s_view.Players.Exists(p => p.Damage > 0);
    public static MeterView Current => ShowingResult ? s_snapshot : s_view;
    public static IEnumerable<MeterPlayer> Members => s_members.Values;

    static MeterView NewView() => new() { TimeElapsed = GameState.TimeElapsed };

    public static void Reset()
    {
        s_members.Clear();
        s_departed.Clear();
        s_view = NewView();
        s_snapshot = null;
        s_windowSecondsCount = 0;
        PlotVersion++;
    }

    static int ColorIndex(PartyMember member) =>
        member.IsMyself ? 0 : member.IsNpc ? 5 : Math.Clamp(member.Index, 0, 3) + 1;

    public static void HandleMemberJoin(PartyMember member)
    {
        if (s_members.ContainsKey(member.Id)) return;
        double now = GameState.TimeElapsed;
        bool midQuest = GameState.Quest != null && !s_addingParty;
        var player = midQuest ? TakeDeparted(member) : null;
        if (player != null)
        {
            // the same hunter came back: continue their damage and time line
            player.Id = member.Id;
            player.Member = member;
            player.DamageOffset = player.Damage - member.Damage;
            var last = player.Stints[^1];
            if (now - last.Leave <= RejoinMergeSeconds) player.Stints[^1] = (last.Join, -1);
            else player.Stints.Add((now, -1));
        }
        else
        {
            // a mid-quest joiner may take over a slot whose synced damage still holds the previous hunter's
            int offset = midQuest ? -member.Damage : 0;
            player = new MeterPlayer
            {
                Id = member.Id,
                Member = member,
                Name = member.Name,
                Damage = member.Damage + offset,
                DamageOffset = offset,
                Weapon = member.Weapon,
                HunterRank = member.HunterRank,
                IsUser = member.IsMyself,
                IsNpc = member.IsNpc,
                ColorIndex = ColorIndex(member),
                JoinedAt = now,
                FirstHitAt = member.Damage + offset > 0 ? now : -1,
            };
            player.Stints.Add((now, -1));
        }
        s_members[member.Id] = player;
        s_view.Players.Add(player);
        PlotVersion++;
        Log.Debug(string.Format(CultureInfo.InvariantCulture, "added player {0} | {1:F2} to party", member.Name, player.JoinedAt));
    }

    public static void HandleMemberLeave(PartyMember member)
    {
        if (!s_members.TryGetValue(member.Id, out var player)) return;
        s_members.Remove(member.Id);
        s_view.Players.Remove(player);
        if (GameState.Quest != null)
        {
            player.Stints[^1] = (player.Stints[^1].Join, GameState.TimeElapsed);
            AddTimelinePoint(player, true);
            s_departed.Add(player);
        }
        PlotVersion++;
        Log.Debug("removed player " + member.Name + " from party");
    }

    static MeterPlayer TakeDeparted(PartyMember member)
    {
        int i = s_departed.FindIndex(p => p.Name == member.Name && p.IsNpc == member.IsNpc);
        if (i < 0) return null;
        var player = s_departed[i];
        s_departed.RemoveAt(i);
        return player;
    }

    static void AddCurrentParty()
    {
        s_addingParty = true;
        try
        {
            foreach (var member in Player.Party.Values) HandleMemberJoin(member);
        }
        finally
        {
            s_addingParty = false;
        }
    }

    static void ResetMembers()
    {
        s_members.Clear();
        s_departed.Clear();
        s_view.Players.Clear();
        PlotVersion++;
    }

    static double CalculateDps(MeterPlayer player)
    {
        double elapsed = s_view.TimeElapsed;
        double time = Config.DpsStrategy switch
        {
            "RelativeToQuest" => elapsed,
            "RelativeToFirstHit" => elapsed - Math.Min(elapsed, player.FirstHitAt),
            _ => elapsed - Math.Min(elapsed, player.JoinedAt),
        };
        return player.Damage / Math.Max(1, time);
    }

    static void AddDamageHistory(MeterPlayer player, int damage)
    {
        int size = Math.Max(1, Config.PlotSamplingSeconds);
        while (player.DamageHistory.Count >= size) player.DamageHistory.RemoveAt(0);
        player.DamageHistory.Add(damage);
    }

    static double PlotValue(MeterPlayer player) => Config.PlotStrategy switch
    {
        "TotalDamage" => player.Damage,
        "MovingAverageDamagePerSecond" =>
            (player.Damage - (player.DamageHistory.Count > 0 ? player.DamageHistory[0] : 0)) / (double)Config.PlotSamplingSeconds,
        _ => player.Dps,
    };

    static void DiscardOldPoints(MeterPlayer player)
    {
        double window = Config.PlotWindowSeconds;
        int first = 0;
        while (first < player.PlotX.Count && s_view.TimeElapsed - player.PlotX[first] > window) first++;
        if (first == 0) return;
        player.PlotX.RemoveRange(0, first);
        player.PlotY.RemoveRange(0, first);
    }

    static void AddPlotPoint(MeterPlayer player)
    {
        player.PlotX.Add(s_view.TimeElapsed);
        player.PlotY.Add(PlotValue(player));
        if (Config.DiscardOldPlots) DiscardOldPoints(player);
        if (player.PlotX.Count > MaxPlotPoints)
        {
            Thin(player.PlotX);
            Thin(player.PlotY);
        }
    }

    // damage over time for the hunt history, every two seconds
    static void AddTimelinePoint(MeterPlayer player, bool force)
    {
        var timeline = player.Timeline;
        double time = s_view.TimeElapsed;
        if (!force && timeline.Count > 0 && time - timeline[^1].Time < 2) return;
        timeline.Add((time, player.Damage));
        if (timeline.Count <= 5000) return;
        int count = 0;
        for (int i = 0; i < timeline.Count; i += 2) timeline[count++] = timeline[i];
        timeline.RemoveRange(count, timeline.Count - count);
    }

    static void Thin(List<double> values)
    {
        double last = values[^1];
        int count = 0;
        for (int i = 0; i < values.Count; i += 2) values[count++] = values[i];
        values.RemoveRange(count, values.Count - count);
        values.Add(last);
    }

    static void Recalculate()
    {
        double sampling = Config.PlotSamplingSeconds;
        int secondsCount = (int)Math.Floor(s_view.TimeElapsed % sampling);
        bool hasBeenOneSecond = secondsCount != s_windowSecondsCount;
        s_windowSecondsCount = secondsCount;

        double total = 0;
        foreach (var player in s_members.Values) total += player.Damage;

        double maxAxisY = 5;
        foreach (var player in s_members.Values)
        {
            player.Percentage = total > 0 ? player.Damage / total * 100 : 0;
            if (hasBeenOneSecond) AddDamageHistory(player, player.Damage);
            double newDps = CalculateDps(player);
            player.IsIncreasing = newDps > player.Dps;
            player.Dps = newDps;
            player.Weapon = player.Member.Weapon;
            player.HunterRank = player.Member.HunterRank;
            AddPlotPoint(player);
            if (GameState.Quest != null) AddTimelinePoint(player, false);
            foreach (double y in player.PlotY)
            {
                if (y > maxAxisY) maxAxisY = y;
            }
        }
        s_view.MaxPlotValue = maxAxisY;
        s_view.Players.Sort((a, b) =>
        {
            if (a.Damage != b.Damage) return b.Damage.CompareTo(a.Damage);
            return string.CompareOrdinal(a.Id.ToString(CultureInfo.InvariantCulture), b.Id.ToString(CultureInfo.InvariantCulture));
        });
        PlotVersion++;
    }

    public static void HandleDamageDealt(PartyMember member)
    {
        if (member.Damage <= 0) return;
        if (!s_members.TryGetValue(member.Id, out var player)) return;
        int damage = Math.Max(0, member.Damage + player.DamageOffset);
        if (damage <= 0) return;
        if (player.Damage <= 0) player.FirstHitAt = GameState.TimeElapsed;
        player.Damage = damage;
    }

    public static void HandleQuestStart(Quest quest)
    {
        Combat.Start();
        s_snapshot = null;
        ResetMembers();
        AddCurrentParty();
        s_view.MaxDeaths = quest.MaxDeaths;
        s_view.Deaths = quest.Deaths;
    }

    public static void HandleQuestEnd(Quest quest, double timeElapsed)
    {
        s_view.TimeElapsed = timeElapsed;
        Recalculate();
        foreach (var player in s_view.Players) AddTimelinePoint(player, true);
        History.Record(quest, s_view, s_departed, Combat.Finish(timeElapsed));
        s_snapshot = s_view;
        s_members.Clear();
        s_departed.Clear();
        s_view = NewView();
        PlotVersion++;
    }

    public static void HandleStageUpdate()
    {
        if (GameState.Quest != null) return;
        if (Player.InHub) s_snapshot = null;
        ResetMembers();
        AddCurrentParty();
        s_view.MaxDeaths = 0;
    }

    public static void HandleTimeElapsedChange(double timeElapsed)
    {
        const double precision = 0.5;
        double lastUpdate = s_view.TimeElapsed % precision;
        double newUpdate = timeElapsed % precision;
        s_view.TimeElapsed = timeElapsed;
        if (newUpdate < lastUpdate) Recalculate();
    }

    public static void Update()
    {
        if (GameState.Quest == null) return;
        s_view.Deaths = GameState.Quest.Deaths;
        s_view.MaxDeaths = GameState.Quest.MaxDeaths;
    }
}

sealed class MeterPlayer
{
    public ulong Id;
    public PartyMember Member;
    public string Name;
    public int Damage;
    public int Weapon;
    public int HunterRank;
    public bool IsUser;
    public bool IsNpc;
    public int ColorIndex;
    public int DamageOffset; // added to the game's counter, see HandleMemberJoin
    public readonly List<(double Join, double Leave)> Stints = []; // time in the quest, Leave -1 until the end
    public double JoinedAt;
    public double FirstHitAt;
    public double Dps;
    public double Percentage;
    public bool IsIncreasing;
    public readonly List<double> PlotX = [];
    public readonly List<double> PlotY = [];
    public readonly List<int> DamageHistory = [];
    public readonly List<(double Time, int Damage)> Timeline = [];
}

sealed class MeterView
{
    public readonly List<MeterPlayer> Players = [];
    public double TimeElapsed;
    public int Deaths;
    public int MaxDeaths;
    public double MaxPlotValue = 5;
}
