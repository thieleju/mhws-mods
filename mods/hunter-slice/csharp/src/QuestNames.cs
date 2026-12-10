using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;

namespace HunterSlice;

static unsafe class QuestNames
{
    const int MaxAttempts = 3, LookupsPerFrame = 4;
    const double RetrySeconds = 5;

    static readonly ConcurrentDictionary<int, string> s_names = new();
    static readonly ConcurrentDictionary<int, (int Attempts, double Next)> s_pending = new();
    static double s_nextCapture;
    static int s_targetVersion = -1;
    static Quest s_capturing;

    public static string Title(int id)
    {
        if (s_names.TryGetValue(id, out string name)) return name;
        s_pending.TryAdd(id, (0, 0));
        return Fallback(id);
    }

    static string Fallback(int id) => "Quest " + id.ToString(CultureInfo.InvariantCulture);

    public static void Frame(double now)
    {
        CaptureActive(now);
        if (s_pending.IsEmpty) return;
        int budget = LookupsPerFrame;
        foreach (var (id, state) in s_pending)
        {
            if (state.Next > now) continue;
            if (budget-- <= 0) break;
            string name = ById(id);
            if (name == null) s_pending[id] = (state.Attempts, now + RetrySeconds);
            else if (name.Length > 0)
            {
                s_names[id] = name;
                s_pending.TryRemove(id, out _);
            }
            else if (state.Attempts + 1 >= MaxAttempts)
            {
                Log.Debug("no title for mission " + id);
                s_names[id] = Fallback(id);
                s_pending.TryRemove(id, out _);
            }
            else s_pending[id] = (state.Attempts + 1, now + RetrySeconds);
        }
    }

    // investigations share one mission id, only the running quest's own title names their monster
    static void CaptureActive(double now)
    {
        var quest = GameState.Quest;
        if (quest == null || now < s_nextCapture) return;
        s_nextCapture = now + 1;
        if (quest != s_capturing)
        {
            s_capturing = quest;
            s_targetVersion = -1;
        }
        if (quest.Title == null)
        {
            ulong manager = Host.ManagedSingleton("app.MissionManager");
            ulong active = manager != 0 ? Call("app.MissionManager", "get_ActiveQuestData()", manager) ?? 0 : 0;
            string title = active != 0 ? TitleText(Call("app.cActiveQuestData", "get_TitleText()", active) ?? 0) : null;
            if (!string.IsNullOrEmpty(title)) quest.Title = title;
        }
        // the quest starts while still in the hub, the map is the one hunted in
        if (quest.Stage == null && Player.InHuntingZone && Player.StageId >= 0) quest.Stage = StageName(Player.StageId);
        int version = quest.TargetVersion;
        if (version != s_targetVersion && TargetNames(quest.Targets()) is string targets)
        {
            s_targetVersion = version;
            quest.Target = targets;
            Log.Debug("quest " + quest.Title + ": " + targets + " in " + quest.Stage);
        }
    }

    static string TargetNames((int Id, int Role, int Legendary)[] targets)
    {
        if (targets.Length == 0) return null;
        nint method = Sdk.CachedMethod("app.EnemyDef", "Name(app.EnemyDef.ID, app.EnemyDef.ROLE_ID, app.EnemyDef.LEGENDARY_ID)");
        var names = new List<string>();
        byte* result = stackalloc byte[136];
        foreach (var (id, role, legendary) in targets)
        {
            if (!Sdk.InvokeInto(method, 0, [id, role, legendary], result)) return null;
            string name = GameThread.Message(result);
            if (string.IsNullOrEmpty(name)) return null;
            if (!names.Contains(name)) names.Add(name);
        }
        return string.Join(" and ", names);
    }

    static string StageName(int stage)
    {
        nint method = Sdk.CachedMethod("app.GUIUtilApp.MapUtil", "getStageFullName(app.FieldDef.STAGE, System.Guid)");
        byte* guid = stackalloc byte[16];
        new System.Span<byte>(guid, 16).Clear();
        if (method == 0 || Sdk.Invoke(method, 0, [stage, (nint)guid]) == null) return null;
        return GameThread.Message(guid);
    }

    static string ById(int id)
    {
        ulong manager = Host.ManagedSingleton("app.MissionManager");
        if (manager == 0) return null;
        ulong? data = Call("app.MissionManager", "getQuestData(app.MissionIDList.ID)", manager, id);
        if (data == null) return null;
        if (data == 0) return "";
        ulong info = Call("app.QuestUtil", "getQuestTitleText(app.user_data.QuestData)", 0, (nint)data.Value) ?? 0;
        return TitleText(info) ?? "";
    }

    static string TitleText(ulong info)
    {
        if (info == 0) return null;
        ulong text = Call("app.MessageUtil", "createQuestTitleMessage(ace.cGUIMessageInfo)", 0, (nint)info) ?? 0;
        return GameThread.CleanText(Sdk.ManagedString(text));
    }

    static ulong? Call(string type, string signature, ulong self, params nint[] args)
    {
        nint method = Sdk.CachedMethod(type, signature);
        return method == 0 ? null : Sdk.Invoke(method, (nint)self, args);
    }
}
