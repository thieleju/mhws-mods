using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HunterSlice;

// localized texts from the game's message tables: attack names, items, echo waves, special ammo
static unsafe class GameTexts
{
    const int WeaponTypes = 14, MusicSkillEchoWave = 48;

    static readonly GameMethod MessageGet = new("via.gui.message", "get(System.Guid)");
    static readonly GameMethod EchoWaveName = new("app.Wp05Def", "MusicSkillName(app.Wp05Def.WP05_MUSIC_SKILL_TYPE, app.Wp05Def.WP05_MUSIC_SKILL_HIGH_FREQ_TYPE)");
    static readonly GameMethod ItemName = new("app.ItemDef", "Name(app.ItemDef.ID)");
    static readonly GameMethod SpecialAmmoName = new("app.WeaponUtil", "getWp13SpecialAmmoName(app.Wp13Def.SPECIAL_AMMO_TYPE)");
    static readonly GameSingleton VariousData = new("app.VariousDataManager");
    static readonly GameField Setting = new("app.VariousDataManager", "_Setting", 0x50);
    static readonly GameField GuideSetting = new("app.user_data.VariousDataManagerSetting", "_ActionGuideSetting", 0xF8);
    static readonly GameField ExcelValues = new("ace.user_data.ExcelUserData", "_Values", 0x20);

    static readonly Dictionary<int, int> s_aliases = new() { [-90670656] = 1763677568, [1088001664] = 1497865856, [8482] = 1897592832 };
    static Dictionary<int, byte[]> s_guides;

    static readonly GameTextCache<int> s_attacks = new(ResolveAttack, 8, attempts: 3, retrySeconds: 2);
    static readonly GameTextCache<int> s_echoWaves = new(id => Resolve(EchoWaveName, [MusicSkillEchoWave, id]), 4);
    static readonly GameTextCache<int> s_items = new(id => Resolve(ItemName, [id]), 4);
    static readonly GameTextCache<int> s_specialAmmo = new(id => Resolve(SpecialAmmoName, [id]), 4);

    public static int Version => GameTextCache.Version;

    // action guide id -> the attack name the game shows in its action guide
    public static string Attack(int guide)
    {
        if (guide == -1) return null;
        return s_attacks.Get(guide) ?? (s_aliases.TryGetValue(guide, out int alias) ? s_attacks.Get(alias) : null);
    }

    public static string EchoWave(int highFreq) => s_echoWaves.Get(highFreq) ?? "Echo Wave";

    public static string Item(int item) => s_items.Get(item) ?? "Item " + item.ToString(CultureInfo.InvariantCulture);

    public static string SpecialAmmo(int type) => s_specialAmmo.Get(type);

    public static void Frame(double now)
    {
        s_attacks.Resolve(now);
        s_echoWaves.Resolve(now);
        s_items.Resolve(now);
        s_specialAmmo.Resolve(now);
    }

    // game thread only
    public static string Message(byte* guid) => CleanText(Sdk.ManagedString(MessageGet.Static([(nint)guid])));

    public static string CleanText(string text)
    {
        if (text == null) return null;
        var sb = new StringBuilder(text.Length);
        bool tag = false, space = false;
        foreach (char c in text)
        {
            if (c == '<') tag = true;
            else if (c == '>' && tag) tag = false;
            else if (!tag)
            {
                if (char.IsWhiteSpace(c)) space = sb.Length > 0;
                else
                {
                    if (space) sb.Append(' ');
                    space = false;
                    sb.Append(c);
                }
            }
        }
        string result = sb.ToString();
        return result.Contains("#Rejected#") ? "" : result;
    }

    // static methods that return the System.Guid of a message
    static string Resolve(GameMethod method, System.ReadOnlySpan<nint> args)
    {
        byte* result = stackalloc byte[136];
        if (!method.Into(0, args, result)) return null;
        string text = Message(result);
        return string.IsNullOrEmpty(text) ? null : text;
    }

    static string ResolveAttack(int guide)
    {
        if (s_guides == null || s_guides.Count == 0) s_guides = LoadGuides();
        if (s_guides.Count == 0) return null;
        if (!s_guides.TryGetValue(guide, out byte[] guid)) return "";
        fixed (byte* pointer = guid) return Message(pointer) ?? "";
    }

    static Dictionary<int, byte[]> LoadGuides()
    {
        var guides = new Dictionary<int, byte[]>();
        ulong guideSetting = GuideSetting.Ptr(Setting.Ptr(VariousData.Get()));
        if (guideSetting == 0) return guides;
        AddList(guides, guideSetting, "Common");
        for (int w = 0; w < WeaponTypes; w++) AddList(guides, guideSetting, "Wp" + w.ToString("00", CultureInfo.InvariantCulture));
        Log.Debug("action guide names: " + guides.Count);
        return guides;
    }

    // the lists differ per weapon only in their element class, read once when the guides load
    static void AddList(Dictionary<int, byte[]> guides, ulong guideSetting, string suffix)
    {
        int field = Sdk.FieldOffset("app.user_data.cActionGuideDataSetting", "_ActionGuideName_" + suffix, -1);
        if (field < 0) return;
        ulong array = ExcelValues.Ptr(Mem.Ptr(guideSetting + (ulong)field));
        int count = System.Math.Min(Mem.ArrayLength(array), 4096);
        string data = "app.user_data.ActionGuideData_" + suffix + "Name.cData";
        int nameOffset = Sdk.FieldOffset(data, "_ActionName", 0x10), actionOffset = Sdk.FieldOffset(data, "_Action", 0x20);
        for (int i = 0; i < count; i++)
        {
            ulong entry = Mem.Ptr(array + 0x20 + (ulong)i * 8);
            if (entry == 0 || Mem.I32(entry + (ulong)actionOffset) is not int action) continue;
            var guid = new byte[16];
            if (Mem.Bytes(entry + (ulong)nameOffset, guid, 16)) guides.TryAdd(action, guid);
        }
    }
}
