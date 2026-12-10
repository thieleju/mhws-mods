using System.Collections.Generic;
using System.Globalization;

namespace HunterSlice;

// scan thread -> game thread: what the running quest needs names for
sealed record QuestLabelRequest(Quest Quest, (int Id, int Role, int Legendary)[] Targets, int TargetVersion, int StageId);

// game thread -> scan thread: the names found so far, applied to the quest by the scan thread
sealed record QuestLabels(Quest Quest, string Title, string Target, string Stage);

// quest titles, target monster and map names, looked up on the game thread
static unsafe class QuestNames
{
    static readonly GameSingleton MissionManager = new("app.MissionManager");
    static readonly GameMethod ActiveQuestData = new("app.MissionManager", "get_ActiveQuestData()");
    static readonly GameMethod ActiveTitle = new("app.cActiveQuestData", "get_TitleText()");
    static readonly GameMethod QuestData = new("app.MissionManager", "getQuestData(app.MissionIDList.ID)");
    static readonly GameMethod QuestTitleText = new("app.QuestUtil", "getQuestTitleText(app.user_data.QuestData)");
    static readonly GameMethod TitleMessage = new("app.MessageUtil", "createQuestTitleMessage(ace.cGUIMessageInfo)");
    static readonly GameMethod EnemyName = new("app.EnemyDef", "Name(app.EnemyDef.ID, app.EnemyDef.ROLE_ID, app.EnemyDef.LEGENDARY_ID)");
    static readonly GameMethod StageFullName = new("app.GUIUtilApp.MapUtil", "getStageFullName(app.FieldDef.STAGE, System.Guid)");

    static readonly GameTextCache<int> s_titles = new(ById, 4, attempts: 3, retrySeconds: 5);

    static volatile QuestLabelRequest s_request;
    static volatile QuestLabels s_labels;
    static double s_nextCapture;
    static int s_targetVersion = -1;

    public static string Title(int id) => s_titles.Get(id) ?? "Quest " + id.ToString(CultureInfo.InvariantCulture);

    // scan thread: asks for the running quest's names and copies over what the game thread found
    public static void Exchange(Quest quest, int stageId)
    {
        if (quest == null)
        {
            s_request = null;
            return;
        }
        var request = s_request;
        if (request?.Quest != quest || request.TargetVersion != quest.TargetVersion || request.StageId != stageId)
            s_request = new QuestLabelRequest(quest, quest.Targets(), quest.TargetVersion, stageId);
        if (s_labels is not { } labels || labels.Quest != quest) return;
        quest.Title = labels.Title ?? quest.Title;
        quest.Target = labels.Target ?? quest.Target;
        quest.Stage = labels.Stage ?? quest.Stage;
    }

    public static void Frame(double now)
    {
        CaptureActive(now);
        s_titles.Resolve(now);
    }

    // investigations share one mission id, only the running quest's own title names their monster
    static void CaptureActive(double now)
    {
        var request = s_request;
        if (request == null || now < s_nextCapture) return;
        s_nextCapture = now + 1;
        var labels = s_labels;
        if (labels?.Quest != request.Quest)
        {
            labels = new QuestLabels(request.Quest, null, null, null);
            s_targetVersion = -1;
        }
        string title = labels.Title ?? TitleText(ActiveTitle.On(ActiveQuestData.On(MissionManager.Get())));
        // the quest starts while still in the hub, the map is the one hunted in
        string stage = labels.Stage ?? (request.StageId >= 0 ? StageName(request.StageId) : null);
        string target = labels.Target;
        if (request.TargetVersion != s_targetVersion && TargetNames(request.Targets) is string targets)
        {
            s_targetVersion = request.TargetVersion;
            target = targets;
            Log.Debug("quest " + title + ": " + targets + " in " + stage);
        }
        if (string.IsNullOrEmpty(title)) title = null;
        if (title != labels.Title || stage != labels.Stage || target != labels.Target || labels != s_labels)
            s_labels = new QuestLabels(request.Quest, title, target, stage);
    }

    static string TargetNames((int Id, int Role, int Legendary)[] targets)
    {
        if (targets.Length == 0) return null;
        var names = new List<string>();
        byte* result = stackalloc byte[136];
        foreach (var (id, role, legendary) in targets)
        {
            if (!EnemyName.Into(0, [id, role, legendary], result)) return null;
            string name = GameTexts.Message(result);
            if (string.IsNullOrEmpty(name)) return null;
            if (!names.Contains(name)) names.Add(name);
        }
        return string.Join(" and ", names);
    }

    static string StageName(int stage)
    {
        byte* guid = stackalloc byte[16];
        new System.Span<byte>(guid, 16).Clear();
        if (StageFullName.TryCall(0, [stage, (nint)guid]) == null) return null;
        string name = GameTexts.Message(guid);
        return string.IsNullOrEmpty(name) ? null : name;
    }

    static string ById(int id)
    {
        ulong manager = MissionManager.Get();
        if (manager == 0) return null;
        ulong? data = QuestData.TryCall(manager, [id]);
        if (data is not ulong questData) return null;
        if (questData == 0) return "";
        string title = TitleText(QuestTitleText.Static([(nint)questData]));
        return string.IsNullOrEmpty(title) ? null : title;
    }

    static string TitleText(ulong info) => info == 0 ? null : GameTexts.CleanText(Sdk.ManagedString(TitleMessage.Static([(nint)info])));
}
