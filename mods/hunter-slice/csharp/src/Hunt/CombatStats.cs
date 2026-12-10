using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace HunterSlice;

sealed class CombatStats
{
    public int Hits;
    public double Physical, Element, Fixed, Biggest;
    public List<MotionStat> Motions = [];
    public List<BuffStat> Buffs = [];
}

sealed class MotionStat
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public MotionKind Kind;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public ItemRole Role;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Item;
    public int Guide = -1, SubGuide = -1, Weapon = -1;
    public string Type, SubType;
    public int Hits;
    public double Damage, Max;
}

sealed class BuffStat
{
    public string Id, Name, Group;
    public float[] Segments = [];

    public double Uptime(double duration)
    {
        double active = 0;
        for (int i = 0; i + 1 < Segments.Length; i += 2) active += Segments[i + 1] - Segments[i];
        return duration > 0 ? Math.Clamp(active / duration, 0, 1) : 0;
    }
}
