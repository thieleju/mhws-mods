using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;

namespace HunterSlice;

// action guide ids -> the attack names the game shows in its action guide
static unsafe class MotionNames
{
    const int ResolvesPerFrame = 8, WeaponTypes = 14;

    static readonly ConcurrentDictionary<int, string> s_names = new();
    static readonly ConcurrentQueue<int> s_requests = new();
    static readonly ConcurrentDictionary<int, byte> s_requested = new();
    static Dictionary<int, byte[]> s_guids;
    static volatile int s_version;

    // changes whenever a name resolves, so views can refresh cached rows
    public static int Version => s_version;

    static readonly Dictionary<int, int> s_aliases = new() { [-90670656] = 1763677568, [1088001664] = 1497865856, [8482] = 1897592832 };

    public static string Name(int guide)
    {
        if (guide == -1) return null;
        return Lookup(guide) ?? (s_aliases.TryGetValue(guide, out int alias) ? Lookup(alias) : null);
    }

    static string Lookup(int guide)
    {
        if (s_names.TryGetValue(guide, out string name)) return name.Length > 0 ? name : null;
        if (s_requested.TryAdd(guide, 0)) s_requests.Enqueue(guide);
        return null;
    }

    enum TextKind : long { EchoWave = 1, Item = 2, SpecialAmmo = 3 }

    static readonly ConcurrentDictionary<long, string> s_texts = new();
    static readonly ConcurrentQueue<long> s_textRequests = new();

    public static string EchoWave(int highFreq) => Text(TextKind.EchoWave, highFreq, "Echo Wave");

    public static string Item(int item) => Text(TextKind.Item, item, "Item " + item);

    public static string SpecialAmmo(int type) => Text(TextKind.SpecialAmmo, type, null);

    static string Text(TextKind kind, int id, string fallback)
    {
        long key = (long)kind << 32 | (uint)id;
        if (s_texts.TryGetValue(key, out string text)) return text.Length > 0 ? text : fallback;
        if (s_texts.TryAdd(key, "")) s_textRequests.Enqueue(key);
        return fallback;
    }

    public static void Frame()
    {
        while (s_textRequests.TryDequeue(out long key)) ResolveText(key);
        if (s_requests.IsEmpty) return;
        if (s_guids == null || s_guids.Count == 0)
        {
            s_guids = LoadGuids();
            if (s_guids.Count == 0) return;
        }
        for (int i = 0; i < ResolvesPerFrame && s_requests.TryDequeue(out int guide); i++)
        {
            string text = null;
            if (s_guids.TryGetValue(guide, out byte[] guid))
                fixed (byte* pointer = guid) text = GameThread.Message(pointer);
            s_names[guide] = text ?? "";
            s_version++;
        }
    }

    static void ResolveText(long key)
    {
        int id = (int)(uint)key;
        nint method = (TextKind)(key >> 32) switch
        {
            TextKind.EchoWave => Sdk.CachedMethod("app.Wp05Def", "MusicSkillName(app.Wp05Def.WP05_MUSIC_SKILL_TYPE, app.Wp05Def.WP05_MUSIC_SKILL_HIGH_FREQ_TYPE)"),
            TextKind.Item => Sdk.CachedMethod("app.ItemDef", "Name(app.ItemDef.ID)"),
            _ => Sdk.CachedMethod("app.WeaponUtil", "getWp13SpecialAmmoName(app.Wp13Def.SPECIAL_AMMO_TYPE)"),
        };
        byte* result = stackalloc byte[136];
        bool ok = (TextKind)(key >> 32) == TextKind.EchoWave
            ? Sdk.InvokeInto(method, 0, [48, id], result)
            : Sdk.InvokeInto(method, 0, [id], result);
        string text = ok && method != 0 ? GameThread.Message(result) : null;
        if (string.IsNullOrEmpty(text)) return;
        s_texts[key] = text;
        s_version++;
    }

    static Dictionary<int, byte[]> LoadGuids()
    {
        var guids = new Dictionary<int, byte[]>();
        ulong manager = Host.ManagedSingleton("app.VariousDataManager");
        ulong setting = manager != 0 ? Mem.Ptr(manager + (ulong)Sdk.FieldOffset("app.VariousDataManager", "_Setting", 0x50)) : 0;
        ulong guideSetting = setting != 0
            ? Mem.Ptr(setting + (ulong)Sdk.FieldOffset("app.user_data.VariousDataManagerSetting", "_ActionGuideSetting", 0xF8))
            : 0;
        if (guideSetting == 0) return guids;
        int values = Sdk.FieldOffset("ace.user_data.ExcelUserData", "_Values", 0x20);
        AddList(guids, guideSetting, "Common", values);
        for (int w = 0; w < WeaponTypes; w++) AddList(guids, guideSetting, "Wp" + w.ToString("00", CultureInfo.InvariantCulture), values);
        Log.Debug("action guide names: " + guids.Count);
        return guids;
    }

    static void AddList(Dictionary<int, byte[]> guids, ulong guideSetting, string suffix, int valuesOffset)
    {
        int field = Sdk.FieldOffset("app.user_data.cActionGuideDataSetting", "_ActionGuideName_" + suffix, -1);
        if (field < 0) return;
        ulong list = Mem.Ptr(guideSetting + (ulong)field);
        ulong array = list != 0 ? Mem.Ptr(list + (ulong)valuesOffset) : 0;
        int count = System.Math.Min(Mem.ArrayLength(array), 4096);
        string data = "app.user_data.ActionGuideData_" + suffix + "Name.cData";
        int nameOffset = Sdk.FieldOffset(data, "_ActionName", 0x10), actionOffset = Sdk.FieldOffset(data, "_Action", 0x20);
        for (int i = 0; i < count; i++)
        {
            ulong entry = Mem.Ptr(array + 0x20 + (ulong)i * 8);
            if (entry == 0 || Mem.I32(entry + (ulong)actionOffset) is not int action) continue;
            var guid = new byte[16];
            if (Mem.Bytes(entry + (ulong)nameOffset, guid, 16)) guids.TryAdd(action, guid);
        }
    }
}
