using System;
using System.Runtime.InteropServices;
using System.Text;
using Hexa.NET.ImGui;
using HexaGen.Runtime;

namespace HunterSlice;

static unsafe class Host
{
    const int ApiMajor = 1, ApiMinor = 16;
    const string ImGuiVersion = "1.92";
    const int LuaTypeTable = 5, LuaTypeFunction = 6;

    // layouts of REFramework's include/reframework/API.h
#pragma warning disable CS0649
    struct PluginVersion
    {
        public int Major, Minor, Patch;
        public byte* GameName;
    }

    struct InitializeParam
    {
        public nint Module;
        public PluginVersion* Version;
        public PluginFunctions* Functions;
        public nint RendererData;
        public SdkData* Sdk;
    }

    struct PluginFunctions
    {
        public delegate* unmanaged<delegate* unmanaged<nint, void>, byte> OnLuaStateCreated, OnLuaStateDestroyed;
        public nint OnPresent, OnPreApplicationEntry, OnPostApplicationEntry;
        public nint LockLua, UnlockLua, OnDeviceReset, OnMessage;
        public delegate* unmanaged<byte*, byte*, void> LogError, LogWarn, LogInfo;
        public delegate* unmanaged<byte> IsDrawingUi;
        public nint CreateScriptState, DeleteScriptState;
        public delegate* unmanaged<delegate* unmanaged<nint, void>, byte> OnImGuiFrame, OnImGuiDrawUi;
    }

    struct SdkData
    {
        public SdkFunctions* Functions;
    }

    struct SdkFunctions
    {
        public nint GetTdb, GetResourceManager, GetVmContext, TypeOf;
        public delegate* unmanaged<byte*, nint> GetManagedSingleton;
    }
#pragma warning restore CS0649

    static PluginFunctions* s_functions;
    static SdkFunctions* s_sdk;
    static nint s_module;
    static int s_imgui; // 0 unchecked, 1 ok, -1 unusable
    static volatile bool s_scriptUi;

    [UnmanagedCallersOnly(EntryPoint = "reframework_plugin_required_version")]
    static void RequiredVersion(PluginVersion* version)
    {
        version->Major = ApiMajor;
        version->Minor = ApiMinor;
        version->Patch = 0;
        version->GameName = null;
    }

    [UnmanagedCallersOnly(EntryPoint = "reframework_plugin_initialize")]
    static byte Initialize(InitializeParam* param)
    {
        try
        {
            s_functions = param->Functions;
            s_sdk = param->Sdk->Functions;
            s_module = param->Module;
            // REFramework exports the cimgui API itself
            LibraryLoader.InterceptLibraryLoad += (string name, out nint pointer) =>
            {
                pointer = s_module;
                return name.Contains("cimgui", StringComparison.OrdinalIgnoreCase);
            };
            s_functions->OnImGuiFrame(&OnImGuiFrame);
            s_functions->OnImGuiDrawUi(&OnImGuiDrawUi);
            s_functions->OnLuaStateCreated(&OnLuaStateCreated);
            s_functions->OnLuaStateDestroyed(&OnLuaStateDestroyed);
            Plugin.Start();
            return 1;
        }
        catch (Exception e)
        {
            HunterSlice.Log.Info("initialize failed: " + e);
            return 0;
        }
    }

    static bool ImGuiReady()
    {
        if (s_imgui != 0) return s_imgui > 0;
        string version = Marshal.PtrToStringUTF8((nint)ImGui.GetVersion()) ?? "";
        s_imgui = version.StartsWith(ImGuiVersion, StringComparison.Ordinal) ? 1 : -1;
        if (s_imgui < 0) HunterSlice.Log.Info("REFramework uses ImGui " + version + ", this build needs " + ImGuiVersion + ": overlay disabled");
        return s_imgui > 0;
    }

    static void Guarded(Action action)
    {
        try
        {
            if (ImGuiReady()) action();
        }
        catch (Exception e)
        {
            s_imgui = -1;
            HunterSlice.Log.Info("ImGui setup failed: " + e);
        }
    }

    [UnmanagedCallersOnly]
    static void OnImGuiFrame(nint data) => Guarded(Plugin.Render);

    // own menu entry, only if the settings could not be registered in "Script Generated UI"
    [UnmanagedCallersOnly]
    static void OnImGuiDrawUi(nint data)
    {
        if (!s_scriptUi) Guarded(Plugin.DrawUI);
    }

    // Lua is linked statically and works on REFramework's lua_State, so it must be REFramework's version (5.4.3)
    [DllImport("lua54")]
    static extern int lua_gettop(nint L);

    [DllImport("lua54")]
    static extern void lua_settop(nint L, int index);

    [DllImport("lua54")]
    static extern int lua_getglobal(nint L, byte* name);

    [DllImport("lua54")]
    static extern int lua_getfield(nint L, int index, byte* key);

    [DllImport("lua54")]
    static extern void lua_pushcclosure(nint L, delegate* unmanaged<nint, int> fn, int upvalues);

    [DllImport("lua54")]
    static extern int lua_pcallk(nint L, int args, int results, int handler, nint context, nint continuation);

    [DllImport("lua54")]
    static extern byte* lua_tolstring(nint L, int index, nuint* length);

    [UnmanagedCallersOnly]
    static void OnLuaStateCreated(nint L)
    {
        int top = lua_gettop(L);
        try
        {
            string error = null;
            fixed (byte* re = "re"u8, onDrawUi = "on_draw_ui"u8)
            {
                if (lua_getglobal(L, re) != LuaTypeTable) error = "no 're' table";
                else if (lua_getfield(L, -1, onDrawUi) != LuaTypeFunction) error = "no re.on_draw_ui";
                else
                {
                    lua_pushcclosure(L, &LuaDrawUi, 0);
                    if (lua_pcallk(L, 1, 0, 0, 0, 0) != 0) error = Marshal.PtrToStringUTF8((nint)lua_tolstring(L, -1, null)) ?? "unknown error";
                }
            }
            s_scriptUi = error == null;
            if (error != null) HunterSlice.Log.Info("settings stay in their own menu entry: " + error);

            lua_settop(L, top);
            fixed (byte* re = "re"u8, onFrame = "on_frame"u8)
            {
                if (lua_getglobal(L, re) == LuaTypeTable && lua_getfield(L, -1, onFrame) == LuaTypeFunction)
                {
                    lua_pushcclosure(L, &LuaFrame, 0);
                    if (lua_pcallk(L, 1, 0, 0, 0, 0) != 0) HunterSlice.Log.Info("quest titles unavailable: re.on_frame failed");
                }
                else HunterSlice.Log.Info("quest titles unavailable: no re.on_frame");
            }
        }
        catch (Exception e)
        {
            s_scriptUi = false;
            HunterSlice.Log.Info("registering the settings failed: " + e);
        }
        finally
        {
            lua_settop(L, top);
        }
    }

    [UnmanagedCallersOnly]
    static void OnLuaStateDestroyed(nint L) => s_scriptUi = false;

    [UnmanagedCallersOnly]
    static int LuaFrame(nint L)
    {
        try
        {
            QuestNames.CaptureActive(L);
        }
        catch (Exception e)
        {
            HunterSlice.Log.Once("questtitle:" + e.Message, "quest title failed: " + e.Message);
        }
        return 0;
    }

    [UnmanagedCallersOnly]
    static int LuaDrawUi(nint L)
    {
        Guarded(Plugin.DrawUI);
        try
        {
            QuestNames.Resolve(L);
        }
        catch (Exception e)
        {
            HunterSlice.Log.Info("quest names failed: " + e.Message);
        }
        return 0;
    }

    public static void Log(string message)
    {
        if (s_functions == null) return;
        nint text = Marshal.StringToCoTaskMemUTF8(message);
        try
        {
            fixed (byte* format = "%s"u8) s_functions->LogInfo(format, (byte*)text);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    public static ulong ManagedSingleton(string name)
    {
        byte* text = stackalloc byte[256];
        int length = Encoding.UTF8.GetBytes(name, new Span<byte>(text, 255));
        text[length] = 0;
        return (ulong)s_sdk->GetManagedSingleton(text);
    }

    public static bool IsDrawingUI => s_functions != null && s_functions->IsDrawingUi() != 0;
}
