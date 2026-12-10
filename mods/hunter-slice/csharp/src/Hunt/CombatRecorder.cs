using System;
using System.Collections.Generic;

namespace HunterSlice;

// the local hunter's hits and buffs during one quest, scan thread only
sealed class CombatRecorder
{
    const double SampleSeconds = 0.5, MergeGapSeconds = 1.5;

    static readonly Dictionary<nint, string> s_typeNames = [];
    static readonly byte[] s_consumables = new byte[0xB0];

    readonly CombatStats _stats = new();
    readonly Dictionary<MotionKey, MotionStat> _motions = [];
    readonly Dictionary<string, (BuffStat Stat, List<float> Segments, double Start, double LastSeen)> _buffs = [];
    double _nextSample;

    public CombatRecorder() => HitTracker.Clear();

    public CombatStats Finish(double end)
    {
        Drain();
        _stats.Physical = Math.Round(_stats.Physical);
        _stats.Element = Math.Round(_stats.Element);
        _stats.Fixed = Math.Round(_stats.Fixed);
        _stats.Biggest = Math.Round(_stats.Biggest);
        foreach (var motion in _motions.Values)
        {
            motion.Damage = Math.Round(motion.Damage);
            motion.Max = Math.Round(motion.Max);
        }
        _stats.Motions = [.. _motions.Values];
        _stats.Motions.Sort((a, b) => b.Damage.CompareTo(a.Damage));
        foreach (var (stat, segments, start, lastSeen) in _buffs.Values)
        {
            if (start >= 0) Close(segments, start, Math.Min(end, lastSeen + SampleSeconds));
            if (segments.Count == 0) continue;
            stat.Segments = [.. segments];
            _stats.Buffs.Add(stat);
        }
        return _stats;
    }

    public void Update(double now)
    {
        Drain();
        if (now < _nextSample) return;
        _nextSample = now + SampleSeconds;
        SampleBuffs(now);
    }

    // hits outside of a recorded quest are dropped
    public static void Discard()
    {
        while (HitTracker.TryTake(out _)) { }
    }

    public string Describe() => string.Format(System.Globalization.CultureInfo.InvariantCulture,
        "  hits {0}  attacks {1}  buffs {2}", _stats.Hits, _motions.Count, _buffs.Count);

    void Drain()
    {
        var stats = _stats;
        while (HitTracker.TryTake(out var hit))
        {
            stats.Hits++;
            stats.Biggest = Math.Max(stats.Biggest, hit.Damage);
            // like My Hunt Report: fixed hits count their physical part as fixed, element stays element
            double share = hit.Physical + hit.Element > 0 ? hit.Physical / (hit.Physical + hit.Element) : 1;
            if (hit.Fixed) stats.Fixed += hit.Damage * share;
            else stats.Physical += hit.Damage * share;
            stats.Element += hit.Damage * (1 - share);
            var key = hit.Motion;
            if (!_motions.TryGetValue(key, out var motion))
            {
                motion = new MotionStat
                {
                    Kind = key.Kind, Guide = key.Guide, Type = TypeName(key.Type),
                    SubGuide = key.SubGuide, SubType = TypeName(key.SubType),
                    Weapon = key.Weapon, Item = key.Item, Role = key.Role,
                };
                _motions[key] = motion;
            }
            motion.Hits++;
            motion.Damage += hit.Damage;
            motion.Max = Math.Max(motion.Max, hit.Damage);
        }
    }

    static string TypeName(nint type)
    {
        if (type == 0) return "";
        if (!s_typeNames.TryGetValue(type, out string name)) s_typeNames[type] = name = Sdk.TypeName(type) ?? "";
        return name;
    }

    void SampleBuffs(double now)
    {
        ulong player = Party.Address;
        if (player == 0) return;
        foreach (var (id, name, group, active) in ReadBuffs(player)) Track(id, name, group, active, now);
    }

    void Track(string id, string name, string group, bool active, double now)
    {
        if (!_buffs.TryGetValue(id, out var entry))
        {
            if (!active) return;
            entry = (new BuffStat { Id = id, Name = name, Group = group }, [], -1, now);
        }
        if (active)
        {
            if (entry.Start < 0)
            {
                // short gaps between samples are the same activation
                if (entry.Segments.Count >= 2 && now - entry.Segments[^1] <= MergeGapSeconds)
                {
                    entry.Start = entry.Segments[^2];
                    entry.Segments.RemoveRange(entry.Segments.Count - 2, 2);
                }
                else entry.Start = now;
            }
            entry.LastSeen = now;
        }
        else if (entry.Start >= 0)
        {
            Close(entry.Segments, entry.Start, now);
            entry.Start = -1;
        }
        _buffs[id] = entry;
    }

    static void Close(List<float> segments, double start, double end)
    {
        segments.Add((float)Math.Round(start, 1));
        segments.Add((float)Math.Round(Math.Max(start, end), 1));
    }

    static IEnumerable<(string Id, string Name, string Group, bool Active)> ReadBuffs(ulong player)
    {
        ulong consumables = Mem.ReadPtr(player, AddressMap.Off("Player::Abnormalities::Consumables"));
        bool haveConsumables = consumables != 0 && Mem.Bytes(consumables, s_consumables, s_consumables.Length);
        foreach (var (offset, name, hasMax) in Buffs.Consumables)
        {
            int timer = hasMax ? offset + 4 : offset;
            bool active = haveConsumables && BitConverter.ToSingle(s_consumables, timer) > 0;
            yield return ("item:" + offset.ToString("X"), name, "Items", active);
        }

        ulong songs = Mem.ReadPtr(player, AddressMap.Off("Player::Abnormalities::Songs"));
        ulong songTimers = songs != 0 ? Mem.Ptr(songs + 0x10) : 0;
        int songCount = Math.Min(Mem.ArrayLength(songTimers), 64);
        foreach (var (index, name) in Buffs.Songs)
            yield return ("song:" + index, name, "Songs", index < songCount && Mem.F32(songTimers + 0x20 + (ulong)index * 4) > 0);

        ulong palico = Mem.ReadPtr(player, AddressMap.Off("Player::Abnormalities::PalicoSongs"));
        int palicoCount = Math.Min(Mem.ArrayLength(palico), 32);
        foreach (var (index, name) in Buffs.PalicoSongs)
            yield return ("palico:" + index, name, "Songs", index < palicoCount && Mem.F32(palico + 0x20 + (ulong)index * 4) > 0);

        ulong skills = Mem.ReadPtr(player, AddressMap.Off("Player::Abnormalities::Skills"));
        foreach (var (offset, name, dependsOn, withValue) in Buffs.TimedSkills)
        {
            ulong info = skills != 0 ? Mem.Ptr(skills + (ulong)offset) : 0;
            bool active = info != 0 && (dependsOn == 0 || Mem.I32(info + (ulong)dependsOn) == withValue) && Mem.F32(info + 0x10) > 0;
            yield return ("skill:" + name, name, "Skills", active);
        }
        foreach (var (field, fallback, name) in Buffs.FlagSkills)
        {
            int offset = Buffs.FlagOffset(field, fallback);
            yield return ("skill:" + name, name, "Skills", skills != 0 && Mem.U8(skills + (ulong)offset) == 1);
        }

        ulong debuffs = Mem.ReadPtr(player, AddressMap.Off("Player::Abnormalities::Debuffs"));
        foreach (var (index, offset, name, dependsOn, withValue) in Buffs.Debuffs)
        {
            ulong debuff = debuffs != 0 ? Mem.Ptr(debuffs + 0x10 + (ulong)index * 8) : 0;
            bool active = debuff != 0 && (dependsOn == 0 || Mem.I32(debuff + (ulong)dependsOn) == withValue)
                && Mem.U8(debuff + 0x2F) == 1 && Mem.F32(debuff + (ulong)offset) > 0;
            yield return ("debuff:" + name, name, "Debuffs", active);
        }
    }
}
