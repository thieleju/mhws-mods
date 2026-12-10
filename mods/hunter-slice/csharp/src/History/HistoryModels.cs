using System;
using System.Text.Json.Serialization;

namespace HunterSlice;

sealed class HuntDetail
{
    public float[][] Timelines = [];
    public CombatStats Combat; // only the local hunter's, null for older hunts or when recording was off
}

// history/<id>.json, and the players of the first version's history.jsonl lines
sealed class HuntDetailFile
{
    public PlayerTimeline[] Players = [];
    public CombatStats Combat;
}

sealed class PlayerTimeline
{
    public float[] Timeline = []; // time, damage pairs
}

sealed class HuntRecord
{
    public string Id;
    public DateTimeOffset EndedAt;
    public int QuestId;
    public string QuestName; // as the game titled the running quest, null for older hunts
    public string Target; // target monsters and map, null for older hunts
    public string Stage;
    public string Status = "";
    public double Duration;
    public int Deaths;
    public int MaxDeaths;
    public HuntPlayer[] Players = [];
    public float[] Spark; // null for older hunts

    [JsonIgnore]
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
    public string Name = "";
    [JsonPropertyName("hr")] public int HunterRank;
    public int Weapon;
    [JsonPropertyName("user")] public bool IsUser;
    [JsonPropertyName("npc")] public bool IsNpc;
    [JsonPropertyName("color")] public int ColorIndex;
    public int Damage;
    public double Dps; // as saved, for hunts without JoinedAt and FirstHitAt
    [JsonPropertyName("joined")] public double? JoinedAt; // quest seconds
    [JsonPropertyName("first_hit")] public double? FirstHitAt; // -1 without damage
    public double? Attack;
    public double? Element;
    public double? Affinity;
    public float[] Stints; // join, leave (-1: until the end) pairs; null: the whole quest
}
