using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace HunterSlice;

// (MissionManager.getQuestData -> QuestUtil.getQuestTitleText -> MessageUtil.createQuestTitleMessage),
static unsafe class QuestNames
{
    const int RegistryIndex = -1000000 - 1000; // LUA_REGISTRYINDEX for LUAI_MAXSTACK = 1000000
    const int LuaTypeString = 4, LuaTypeFunction = 6;
    const int MaxAttempts = 3, LookupsPerFrame = 4;
    const double RetrySeconds = 5;

    const string Script = """
        local mission_type = sdk.find_type_definition("app.MissionManager")
        local quest_util = sdk.find_type_definition("app.QuestUtil")
        local message_util = sdk.find_type_definition("app.MessageUtil")
        local get_data = mission_type and mission_type:get_method("getQuestData(app.MissionIDList.ID)")
        local get_title = quest_util and quest_util:get_method("getQuestTitleText(app.user_data.QuestData)")
        local create = message_util and message_util:get_method("createQuestTitleMessage(ace.cGUIMessageInfo)")
        local get_active = mission_type and mission_type:get_method("get_ActiveQuestData()")
        local active_type = sdk.find_type_definition("app.cActiveQuestData")
        local get_active_title = active_type and active_type:get_method("get_TitleText()")
        -- id < 0: the running quest, as the game titles it (investigations name their monster)
        return function(id)
            local manager = sdk.get_managed_singleton("app.MissionManager")
            if manager == nil or create == nil then return nil end
            local info
            if id < 0 then
                if get_active == nil or get_active_title == nil then return "" end
                local active = get_active:call(manager)
                if active == nil then return nil end
                info = get_active_title:call(active)
            else
                if get_data == nil or get_title == nil then return "" end
                local data = get_data:call(manager, id)
                if data == nil then return "" end
                info = get_title:call(nil, data)
            end
            if info == nil then return "" end
            local text = create:call(nil, info)
            if type(text) ~= "string" then return "" end
            text = text:gsub("<[^>]*>", ""):gsub("%s+", " ")
            return text:match("^%s*(.-)%s*$")
        end
        """;

    static readonly ConcurrentDictionary<int, string> s_names = new();
    static readonly ConcurrentDictionary<int, (int Attempts, double Next)> s_pending = new();
    static readonly Stopwatch s_clock = Stopwatch.StartNew();
    static readonly byte[] s_script = Encoding.UTF8.GetBytes(Script);
    static readonly void* s_key = NativeMemory.Alloc(1); // registry key of the lookup function
    static bool s_broken;

    public static string Title(int id)
    {
        if (s_names.TryGetValue(id, out string name)) return name;
        s_pending.TryAdd(id, (0, 0));
        return Fallback(id);
    }

    static string Fallback(int id) => "Quest " + id.ToString(CultureInfo.InvariantCulture);

    static double s_nextCapture;

    // stores the running quest's title in it, called with REFramework's lua_State every frame
    public static void CaptureActive(nint L)
    {
        var quest = GameState.Quest;
        if (s_broken || quest == null || quest.Title != null) return;
        double now = s_clock.Elapsed.TotalSeconds;
        if (now < s_nextCapture) return;
        s_nextCapture = now + 1;
        int top = lua_gettop(L);
        try
        {
            string title = Lookup(L, -1);
            if (!string.IsNullOrEmpty(title))
            {
                quest.Title = title;
                Log.Debug("quest title: " + title);
            }
        }
        catch (Exception e)
        {
            s_broken = true;
            Log.Info("quest names disabled: " + e.Message);
        }
        finally
        {
            lua_settop(L, top);
        }
    }

    public static void Resolve(nint L)
    {
        if (s_broken || s_pending.IsEmpty) return;
        double now = s_clock.Elapsed.TotalSeconds;
        int budget = LookupsPerFrame;
        int top = lua_gettop(L);
        try
        {
            foreach (var (id, state) in s_pending)
            {
                if (state.Next > now) continue;
                if (budget-- <= 0) break;
                string name = Lookup(L, id);
                if (name == null) s_pending[id] = (state.Attempts, now + RetrySeconds); // game not ready
                else if (name.Length > 0)
                {
                    s_names[id] = name;
                    s_pending.TryRemove(id, out _);
                }
                else if (state.Attempts + 1 >= MaxAttempts)
                {
                    // event or arena quests without quest data keep the plain id
                    Log.Debug("no title for mission " + id);
                    s_names[id] = Fallback(id);
                    s_pending.TryRemove(id, out _);
                }
                else s_pending[id] = (state.Attempts + 1, now + RetrySeconds);
            }
        }
        catch (Exception e)
        {
            s_broken = true;
            Log.Info("quest names disabled: " + e.Message);
        }
        finally
        {
            lua_settop(L, top);
        }
    }

    static string Lookup(nint L, int id)
    {
        if (lua_rawgetp(L, RegistryIndex, s_key) != LuaTypeFunction)
        {
            lua_settop(L, -2);
            if (!Load(L)) return null;
            lua_rawgetp(L, RegistryIndex, s_key);
        }
        lua_pushinteger(L, id);
        if (lua_pcallk(L, 1, 1, 0, 0, 0) != 0)
        {
            Log.Debug("quest name " + id + ": " + ToString(L, -1));
            lua_settop(L, -2);
            return null;
        }
        string name = lua_type(L, -1) == LuaTypeString ? ToString(L, -1) : null;
        lua_settop(L, -2);
        return name;
    }

    // compiles the script and keeps the function it returns in the registry
    static bool Load(nint L)
    {
        int status;
        fixed (byte* script = s_script, chunkName = "=hunter_slice_quest_names"u8, mode = "t"u8)
        {
            var source = new Source { Data = script, Length = (nuint)s_script.Length };
            status = lua_load(L, &Read, &source, chunkName, mode);
        }
        if (status == 0) status = lua_pcallk(L, 0, 1, 0, 0, 0);
        if (status != 0 || lua_type(L, -1) != LuaTypeFunction)
        {
            s_broken = true;
            Log.Info("quest names disabled: " + (status != 0 ? ToString(L, -1) : "script returned no function"));
            lua_settop(L, -2);
            return false;
        }
        lua_rawsetp(L, RegistryIndex, s_key);
        return true;
    }

    struct Source
    {
        public byte* Data;
        public nuint Length;
    }

    [UnmanagedCallersOnly]
    static byte* Read(nint L, void* data, nuint* size)
    {
        var source = (Source*)data;
        *size = source->Length;
        source->Length = 0;
        return *size == 0 ? null : source->Data;
    }

    static string ToString(nint L, int index)
    {
        nuint length;
        byte* text = lua_tolstring(L, index, &length);
        return text == null ? "" : Encoding.UTF8.GetString(text, (int)length);
    }

    [DllImport("lua54")]
    static extern int lua_gettop(nint L);

    [DllImport("lua54")]
    static extern void lua_settop(nint L, int index);

    [DllImport("lua54")]
    static extern int lua_load(nint L, delegate* unmanaged<nint, void*, nuint*, byte*> reader, void* data, byte* chunkName, byte* mode);

    [DllImport("lua54")]
    static extern int lua_pcallk(nint L, int args, int results, int handler, nint context, nint continuation);

    [DllImport("lua54")]
    static extern int lua_rawgetp(nint L, int index, void* key);

    [DllImport("lua54")]
    static extern void lua_rawsetp(nint L, int index, void* key);

    [DllImport("lua54")]
    static extern void lua_pushinteger(nint L, long value);

    [DllImport("lua54")]
    static extern int lua_type(nint L, int index);

    [DllImport("lua54")]
    static extern byte* lua_tolstring(nint L, int index, nuint* length);
}
