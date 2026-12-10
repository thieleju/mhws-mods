using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace HunterSlice;

static class GameState
{
    const int MonsterMagic = 0x6D0045;

    public static Quest Quest;
    public static double TimeElapsed;
    public static bool IsHudOpen;

    public static Action<Quest> OnQuestStart;
    public static Action<Quest, double> OnQuestEnd;
    public static Action<double> OnTimeElapsedChange;

    static readonly HashSet<ulong> s_monsters = [];
    static readonly Stopwatch s_clock = Stopwatch.StartNew();
    static double s_stopwatchStart;

    static double Now => s_clock.Elapsed.TotalSeconds;

    public static void Reset()
    {
        Quest = null;
        TimeElapsed = 0;
        IsHudOpen = false;
        s_monsters.Clear();
        s_stopwatchStart = Now;
    }

    static void SetTimeElapsed(double value)
    {
        if (value == TimeElapsed) return;
        TimeElapsed = value;
        OnTimeElapsedChange?.Invoke(value);
    }

    public static void HandleStageUpdate()
    {
        s_stopwatchStart = Now;
        TimeElapsed = 0;
        TargetKeys.ClearMonsters();
    }

    public static void ScanHud()
    {
        ulong address = Mem.Read("Game::GUIManager", AddressMap.Off("GUI::IsNPCIndicatorVisible"));
        int state = address != 0 ? Mem.U8(address) ?? 0 : 0;
        IsHudOpen = state != 2;
    }

    public static void ScanMonsters()
    {
        ulong list = Mem.Read("Game::EnemyManager", AddressMap.Off("Environment::MonsterList"));
        ulong elements = list != 0 ? Mem.Ptr(list) : 0;
        int count = list != 0 ? Mem.I32(list + 8) ?? 0 : 0;
        count = Math.Max(0, Math.Min(700, count));

        var valid = new HashSet<ulong>();
        for (int i = 0; i < count && elements != 0; i++)
        {
            ulong address = Mem.Ptr(elements + 0x20 + (ulong)i * 8);
            if (address != 0) valid.Add(address);
        }

        foreach (ulong address in valid)
        {
            if (s_monsters.Contains(address)) continue;
            int? magic = Mem.ReadPtrI32(address, AddressMap.Off("Monster::Magic"));
            ulong data = Mem.ReadPtr(address, AddressMap.Off("Monster::BasicData"));
            byte? enabled = data != 0 ? Mem.U8(data + 0x10) : null;
            int? category = data != 0 ? Mem.I32(data + 0x54) : null;
            if (magic == MonsterMagic && enabled == 1 && category == 0)
            {
                s_monsters.Add(address);
                Log.Debug(string.Format("monster spawned {0:X} id={1}", address, Mem.I32(data + 0x48) ?? -1));
            }
        }

        s_monsters.RemoveWhere(address =>
        {
            if (valid.Contains(address)) return false;
            Log.Debug(string.Format("monster despawned {0:X}", address));
            return true;
        });

        var quest = Quest;
        foreach (ulong address in s_monsters)
        {
            int key = Mem.ReadPtrI32(address, AddressMap.Off("Monster::TargetKey")) ?? 0;
            TargetKeys.AddMonster(key);
            if (quest == null || !TargetKeys.IsQuestTarget(key)) continue;
            ulong data = Mem.ReadPtr(address, AddressMap.Off("Monster::BasicData"));
            if (data != 0) quest.AddTarget(Mem.I32(data + 0x48) ?? -1, Mem.I32(data + 0x4C) ?? 0, Mem.I32(data + 0x50) ?? 0);
        }
    }

    static bool IsValidTimeSpan(double milliseconds) => !double.IsNaN(milliseconds) && Math.Abs(milliseconds) < 9.2e14;

    static string ToQuestStatus(int successState, float timer)
    {
        if (successState == 1) return "Quit";
        if (successState == 2) return "Success";
        if (successState >= 3) return "Fail";
        return timer > 0 ? "InProgress" : "None";
    }

    static int DecodeEncryptedInteger(ulong address)
    {
        if (address == 0) return 0;
        long value = Mem.I64(address) ?? 0;
        long divisor = Mem.I64(address + 8) ?? 0;
        if (divisor == 0) return 0;
        return (int)(value / divisor);
    }

    static List<int> ReadTargetKeys(ulong array)
    {
        var keys = new List<int>();
        if (array == 0) return keys;
        int count = Math.Max(0, Math.Min(Mem.ArrayLength(array), 20));
        for (int i = 0; i < count; i++)
        {
            int? key = Mem.I32(array + 0x20 + (ulong)i * 8 + 4);
            if (key != null) keys.Add(key.Value);
        }
        return keys;
    }

    public static void ScanQuest()
    {
        ulong dataSlot = Mem.Read("Game::QuestManager", AddressMap.Off("Quest::Data"));
        ulong questPointer = dataSlot != 0 ? Mem.Ptr(dataSlot) : 0;
        ulong infoSlot = Mem.Read("Game::QuestManager", AddressMap.Off("Quest::CurrentInformation"));
        ulong information = infoSlot != 0 ? Mem.Ptr(infoSlot) : 0;
        bool isQuestValid = questPointer != 0 && information != 0;

        if (!isQuestValid && Quest == null)
        {
            SetTimeElapsed(Now - s_stopwatchStart);
            return;
        }

        ulong targetKeysPointer = information != 0 ? Mem.Ptr(information + 0x20) : 0;
        float timer = information != 0 ? Mem.F32(information + 0xE0) ?? 0 : 0;
        float maxTimer = information != 0 ? Mem.F32(information + 0xE4) ?? 0 : 0;
        int successState = information != 0 ? Mem.I32(information + 0x108) ?? 0 : 0;
        int failureState = information != 0 ? Mem.I32(information + 0x114) ?? 0 : 0;
        int maxDeaths = information != 0 ? DecodeEncryptedInteger(information + 0xB8) : 0;

        isQuestValid = isQuestValid && IsValidTimeSpan(maxTimer - timer);

        ulong retrying = Mem.Read("Game::QuestManager", AddressMap.Off("Quest::IsRetrying"));
        bool isRetrying = retrying != 0 && (Mem.U8(retrying) ?? 0) != 0;

        bool hasStarted = failureState == 0 && successState == 0;
        bool isOver = !hasStarted || !isQuestValid || isRetrying;

        if (Quest != null && isOver)
        {
            s_stopwatchStart = Now;
            var quest = Quest;
            quest.Status = ToQuestStatus(successState, timer);
            Quest = null;
            OnQuestEnd?.Invoke(quest, TimeElapsed);
            TargetKeys.ClearQuestTargets();
            Log.Debug("Quest finished");
            return;
        }

        ulong dieCount = Mem.Read("Game::QuestManager", AddressMap.Off("Quest::DieCount"));
        int deaths = DecodeEncryptedInteger(dieCount);
        var keys = ReadTargetKeys(targetKeysPointer);

        void Update(Quest quest)
        {
            quest.MaxDeaths = maxDeaths;
            quest.Deaths = deaths;
            quest.Status = ToQuestStatus(successState, timer);
            quest.TimeLeft = (maxTimer - timer) / 1000.0;
        }

        if (Quest == null && hasStarted && isQuestValid)
        {
            var quest = new Quest { Id = Mem.I32(questPointer + 0x38) ?? 0 };
            Update(quest);
            Quest = quest;

            SetTimeElapsed(timer / 1000.0);
            TargetKeys.SetQuestTargets(keys);
            TargetKeys.ClearMonsters();
            Player.ScanParty();

            OnQuestStart?.Invoke(quest);
            Log.Debug("Quest started: " + quest.Id);
            return;
        }

        if (Quest != null)
        {
            TargetKeys.SetQuestTargets(keys);
            Update(Quest);
        }

        SetTimeElapsed(Quest == null ? 0 : timer / 1000.0);
    }
}

sealed class Quest
{
    public int Id;
    public volatile string Title; // set on the game thread, see QuestNames.CaptureActive
    public volatile string Target; // names of the target monsters seen so far
    public volatile string Stage;
    public volatile int TargetVersion;
    readonly List<(int Id, int Role, int Legendary)> _targets = [];

    // scan thread: a target monster in the area, with role and legendary id for "Tempered" and similar
    public void AddTarget(int id, int role, int legendary)
    {
        if (id < 0) return;
        lock (_targets)
        {
            if (_targets.Contains((id, role, legendary))) return;
            _targets.Add((id, role, legendary));
        }
        TargetVersion++;
    }

    public (int Id, int Role, int Legendary)[] Targets()
    {
        lock (_targets) return [.. _targets];
    }
    public int Deaths;
    public int MaxDeaths;
    public string Status = "None";
    public double TimeLeft;
}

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
