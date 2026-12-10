using System.Collections.Generic;
using System.Linq;

namespace HunterSlice;

static class TargetKeys
{
    static List<int> s_questKeys;
    static readonly HashSet<int> s_monsterKeys = [];

    public static bool HasQuestTargets => s_questKeys != null;

    public static void SetQuestTargets(List<int> keys)
    {
        if (s_questKeys != null && s_questKeys.SequenceEqual(keys)) return;
        s_questKeys = keys;
        Log.Debug("updated quest with target keys (" + string.Join(",", keys) + ")");
    }

    public static void ClearQuestTargets()
    {
        s_questKeys = null;
        Log.Debug("cleared quest target keys");
    }

    public static void AddMonster(int key) => s_monsterKeys.Add(key);
    public static void ClearMonsters() => s_monsterKeys.Clear();
    public static bool IsQuestTarget(int key) => s_questKeys != null && s_questKeys.Contains(key);
    public static bool IsMonster(int key) => s_monsterKeys.Contains(key);

    public static string DescribeQuest() => s_questKeys == null ? "-" : string.Join(",", s_questKeys);

    public static string DescribeMonsters()
    {
        var keys = new List<int>(s_monsterKeys);
        keys.Sort();
        return keys.Count == 0 ? "-" : string.Join(",", keys);
    }
}
