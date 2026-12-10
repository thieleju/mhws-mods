using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using System.Runtime.InteropServices;

namespace HunterSlice;

enum MotionKind : byte { Action, Slinger, EchoWave, Kinsect }

enum ItemRole : byte { None, Ammo, RapidAmmo, Coating }

// Guide is the echo wave's high frequency type for EchoWave
readonly record struct MotionKey(MotionKind Kind, int Guide, nint Type)
{
    public int SubGuide { get; init; } = -1;
    public nint SubType { get; init; }
    public sbyte Weapon { get; init; } = -1;
    public int Item { get; init; }
    public ItemRole Role { get; init; }
}

readonly record struct CapturedHit(float Damage, float Physical, float Element, bool Fixed, MotionKey Motion);

// hooks the hit marker the game shows for each of the local hunter's hits on a monster
static unsafe partial class HitTracker
{
    const int MaxQueued = 4096, MaxShells = 512, MaxForeign = 64, MaxObjects = 64;

    static readonly ConcurrentQueue<CapturedHit> s_hits = new();
    static readonly ConcurrentDictionary<nint, (int Guide, Flags Flags, string Name)> s_actionInfo = new();
    static readonly ConcurrentDictionary<nint, int> s_actionTypeOffsets = new();
    static readonly ConcurrentDictionary<ulong, Shell> s_shells = new();
    static readonly ConcurrentDictionary<ulong, bool> s_foreign = new();
    static readonly ConcurrentDictionary<ulong, bool> s_slingerObjects = new();
    static nint s_method, s_setUp, s_destroy;
    static uint s_hook, s_setUpHook, s_destroyHook;
    static volatile bool s_active;
    static int s_bubbles;
    static MotionKey s_lastAttack;

    [Flags]
    enum Flags : ushort
    {
        None = 0, NonAttack = 1, Slinger = 2, Shot = 4, PorterRide = 8, Nothing = 16, Passive = 32, Insect = 64,
    }

    readonly record struct Shell(MotionKey Motion, bool Bubble);

    public static volatile string State = "off";
    static ulong s_owner, s_character, s_controller, s_subController;
    static int s_queued;
    static long s_calls, s_ticks, s_maxTicks;
    static nint s_actualOwner;
    static int s_seen, s_mine;

    static int s_attackOwner, s_attackData, s_attackObj, s_final, s_physical, s_element;
    static int s_shellOwner, s_parentShell, s_nameHash;

    public static bool Active => s_active;

    public static void Sync(bool wanted)
    {
        if (wanted && s_hook == 0 && State == "off") Install();
        else if (!wanted && s_hook != 0) Uninstall();
    }

    static void Install()
    {
        if (!Sdk.Ready) return;
        s_method = Sdk.FindMethod("app.cEnemyStockDamage.mcEnemyHitMarkManager",
            "playHitMarkEffect(app.cEnemyStockDamage.cCalcDamage, app.HitInfo)");
        if (s_method == 0)
        {
            State = "hit marker method not found";
            Log.Info("damage breakdown disabled: " + State);
            return;
        }
        s_attackOwner = Sdk.FieldOffset("app.HitInfo", "<AttackOwner>k__BackingField", 0x70);
        s_attackData = Sdk.FieldOffset("app.HitInfo", "<AttackData>k__BackingField", 0xD0);
        s_attackObj = Sdk.FieldOffset("app.HitInfo", "<AttackObj>k__BackingField", 0x80);
        s_final = Sdk.FieldOffset("app.cEnemyStockDamage.cCalcDamage", "FinalDamage", 0x90);
        s_physical = Sdk.FieldOffset("app.cEnemyStockDamage.cCalcDamage", "Physical", 0xA0);
        s_element = Sdk.FieldOffset("app.cEnemyStockDamage.cCalcDamage", "Element", 0x38);
        s_shellOwner = Sdk.FieldOffset("ace.ShellBase", "<ShellOwner>k__BackingField", 0x50);
        s_parentShell = Sdk.FieldOffset("ace.ShellBase", "<ParentShell>k__BackingField", 0x58);
        s_nameHash = Sdk.FieldOffset("ace.ShellBase", "<NameHash>k__BackingField", 0x94);
        InstallWeapons();
        s_hook = Sdk.AddHook(s_method, &Pre, &Post);
        s_setUp = Sdk.FindMethod("app.AppShell", "doOnSetUp()");
        s_destroy = Sdk.FindMethod("app.AppShell", "doOnDestroy()");
        if (s_setUp != 0 && s_destroy != 0)
        {
            s_setUpHook = Sdk.AddHook(s_setUp, &SetUpPre, &Post);
            s_destroyHook = Sdk.AddHook(s_destroy, &DestroyPre, &Post);
        }
        else Log.Info("shell hooks not found, shell hits use the current action");
        s_active = s_hook != 0;
        State = s_active ? "on" : "hook could not be added";
        Log.Info("damage breakdown hook: " + State);
    }

    static void Uninstall()
    {
        s_active = false;
        if (s_hook == 0) return;
        Sdk.RemoveHook(s_method, s_hook);
        s_hook = 0;
        if (s_setUpHook != 0) Sdk.RemoveHook(s_setUp, s_setUpHook);
        if (s_destroyHook != 0) Sdk.RemoveHook(s_destroy, s_destroyHook);
        s_setUpHook = s_destroyHook = 0;
        ClearShells();
        State = "off";
    }

    public static ulong Character => s_character;
    public static ulong Owner => s_owner;
    public static string Counts => s_seen + " seen, " + s_mine + " mine";

    static double s_nextResolve;

    // game thread, the same lookup My Hunt Report uses: master player -> hunter character -> game object
    public static void ResolveOwner(double now)
    {
        if (now < s_nextResolve) return;
        s_nextResolve = now + 1;
        ulong manager = Host.ManagedSingleton("app.PlayerManager");
        ulong info = manager != 0 ? Call("app.PlayerManager", "getMasterPlayer()", manager) : 0;
        ulong character = info != 0 ? Call("app.cPlayerManageInfo", "get_Character()", info) : 0;
        ulong gameObject = character != 0 ? Call("via.Component", "get_GameObject()", character) : 0;
        if (gameObject != s_owner)
        {
            Log.Debug("damage breakdown owner: game object 0x" + gameObject.ToString("X"));
            s_foreign.Clear();
            s_slingerObjects.Clear();
        }
        s_character = character;
        s_controller = character != 0 ? Call("app.HunterCharacter", "get_BaseActionController()", character) : 0;
        s_subController = character != 0 ? Call("app.CharacterBase", "get_SubActionController()", character) : 0;
        ResolveWeapon(character);
        s_owner = gameObject;
    }

    public static void Frame()
    {
        if (s_controller == 0) return;
        // echo bubbles hit on their own timer, their hits count for the last attack, as in My Hunt Report
        if (s_bubbles > 0)
        {
            var (guide, type, flags) = Describe(Action(s_controller));
            if (type != 0 && (flags & Flags.NonAttack) == 0) s_lastAttack = Act(guide, type);
        }
        if (s_weapon == Glaive) TrackKinsect();
    }

    // time spent inside the hook on the game thread, for the debug info
    public static string Timing
    {
        get
        {
            long calls = s_calls;
            if (calls == 0) return "not called yet";
            double us = 1e6 / Stopwatch.Frequency;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1} µs per call, max {1:F1} µs, {2:F2} ms in {3} calls (game thread)",
                s_ticks * us / calls, s_maxTicks * us, s_ticks * us / 1000, calls);
        }
    }

    static ulong Call(string type, string signature, ulong self)
    {
        nint method = Sdk.CachedMethod(type, signature);
        return method == 0 ? 0 : Sdk.Invoke(method, (nint)self, []) ?? 0;
    }

    public static bool TryTake(out CapturedHit hit)
    {
        if (!s_hits.TryDequeue(out hit)) return false;
        Interlocked.Decrement(ref s_queued);
        return true;
    }

    public static void Clear()
    {
        while (TryTake(out _)) { }
        s_foreign.Clear();
        s_slingerObjects.Clear();
        ClearShells();
    }

    static void ClearShells()
    {
        s_shells.Clear();
        s_bubbles = 0;
        s_lastAttack = default;
        ClearKinsect();
    }

    [UnmanagedCallersOnly]
    static int Pre(int argc, nint* argv, nint* types, ulong returnAddress)
    {
        if (!s_active || argc < 4) return 0;
        long start = Stopwatch.GetTimestamp();
        try
        {
            Capture((ulong)argv[2], (ulong)argv[3]);
            long ticks = Stopwatch.GetTimestamp() - start;
            s_calls++;
            s_ticks += ticks;
            if (ticks > s_maxTicks) s_maxTicks = ticks;
        }
        catch (Exception e)
        {
            s_active = false;
            State = "stopped after an error";
            Log.Info("damage breakdown stopped: " + e);
        }
        return 0;
    }

    [UnmanagedCallersOnly]
    static void Post(nint* returnValue, nint returnType, ulong returnAddress) { }

    static void Capture(ulong calc, ulong hit)
    {
        ulong owner = s_owner;
        if (owner == 0 || calc == 0 || hit == 0 || s_queued >= MaxQueued) return;
        s_seen++;
        ulong attackOwner = *(ulong*)(hit + (ulong)s_attackOwner);
        if (attackOwner != owner)
        {
            if (s_foreign.ContainsKey(attackOwner)) return;
            // shells, bubbles and similar are owned by their own object, the game resolves them to the hunter
            ulong actual = ActualOwner(hit);
            if (actual != owner)
            {
                // another hunter hitting directly owns the hit itself, later hits of it skip the game call
                if (actual == attackOwner && s_foreign.Count < MaxForeign) s_foreign.TryAdd(attackOwner, true);
                return;
            }
        }
        s_mine++;
        float damage = *(float*)(calc + (ulong)s_final);
        if (!(damage > 0)) return;
        float physical = *(float*)(calc + (ulong)s_physical);
        float element = *(float*)(calc + (ulong)s_element);
        ulong attack = *(ulong*)(hit + (ulong)s_attackData);
        // action type 0 is fixed damage, as My Hunt Report reads it
        int actionTypeOffset = attack != 0 ? ActionTypeOffset(Sdk.TypeOf((nint)attack)) : -1;
        bool isFixed = actionTypeOffset >= 0 && *(int*)(attack + (ulong)actionTypeOffset) == 0;
        var motion = MotionOf(*(ulong*)(hit + (ulong)s_attackObj), owner);
        Interlocked.Increment(ref s_queued);
        s_hits.Enqueue(new CapturedHit(damage, physical, element, isFixed, motion));
    }

    static MotionKey MotionOf(ulong attackObj, ulong owner)
    {
        if (attackObj != 0 && attackObj != owner)
        {
            if (!s_shells.IsEmpty && s_shells.TryGetValue(attackObj, out var shell)) return shell.Bubble ? Crimson(Current(true)) : shell.Motion;
            if (attackObj == s_insectObject) return s_insectTrigger ?? new MotionKey(MotionKind.Kinsect, -1, 0) { Weapon = Glaive };
            if (IsSlingerObject(attackObj)) return new MotionKey(MotionKind.Slinger, -1, 0);
        }
        return Crimson(Current(false));
    }

    // slinger ammo the shell hooks missed, recognized by its object name
    static bool IsSlingerObject(ulong gameObject)
    {
        if (s_slingerObjects.TryGetValue(gameObject, out bool slinger)) return slinger;
        string name = Sdk.ManagedString(Call("via.GameObject", "get_Name()", gameObject), 64) ?? "";
        slinger = name == "Tip" || name.StartsWith("SlingerShell", StringComparison.Ordinal);
        if (s_slingerObjects.Count < MaxObjects) s_slingerObjects.TryAdd(gameObject, slinger);
        return slinger;
    }

    static ulong ActualOwner(ulong hit)
    {
        if (s_actualOwner == 0) s_actualOwner = Sdk.FindMethod("app.HitInfo", "getActualAttackOwner()");
        return s_actualOwner == 0 ? 0 : Sdk.Invoke(s_actualOwner, (nint)hit, []) ?? 0;
    }

    // _ActionType sits in the attack data's concrete class, looked up once per class
    static int ActionTypeOffset(nint type) =>
        type == 0 ? -1 : s_actionTypeOffsets.GetOrAdd(type, t => Sdk.FieldOffset(Sdk.FullTypeName(t), "_ActionType", -1));

    static MotionKey Act(int guide, nint type) => new(MotionKind.Action, guide, type) { Weapon = (sbyte)s_weapon };

    // My Hunt Report's choice between the base and the sub action controller
    static MotionKey Current(bool bubble)
    {
        var (subGuide, subType, subFlags) = Describe(Action(s_subController));
        if ((subFlags & Flags.Slinger) != 0) return new MotionKey(MotionKind.Slinger, -1, 0);
        if ((subFlags & Flags.Shot) != 0) return Act(subGuide, subType);
        var (guide, type, flags) = Describe(Action(s_controller));
        bool sub = subType != 0 && (subFlags & Flags.Nothing) == 0;
        if ((flags & Flags.PorterRide) != 0 && sub) return Act(subGuide, subType);
        if (bubble && (flags & Flags.NonAttack) != 0 && s_lastAttack.Type != 0) return s_lastAttack;
        // the sub action only names the hit when the base action has no name, decided when the name is shown
        bool fallback = sub && subGuide != -1 && (flags & Flags.NonAttack) == 0;
        return fallback ? Act(guide, type) with { SubGuide = subGuide, SubType = subType } : Act(guide, type);
    }

    static (int Guide, nint Type, Flags Flags) Describe(ulong action)
    {
        nint type = action != 0 ? Sdk.TypeOf((nint)action) : 0;
        if (type == 0) return (-1, 0, Flags.None);
        var info = s_actionInfo.GetOrAdd(type, Inspect);
        int guide = info.Guide >= 0 ? Mem.I32(action + (ulong)info.Guide) ?? -1 : -1;
        return (guide, type, info.Flags);
    }

    static string ClassName(nint type) => type == 0 ? null : s_actionInfo.GetOrAdd(type, Inspect).Name;

    static (int, Flags, string) Inspect(nint type)
    {
        string name = Sdk.TypeName(type) ?? "";
        int guide = Sdk.IsDerivedFrom(type, "app.cHunterBaseActionBase") ? Sdk.FieldOffset("app.cHunterBaseActionBase", "_ActionGuideID", 0xE4)
            : Sdk.IsDerivedFrom(type, "app.cHunterSubActionBase") ? Sdk.FieldOffset("app.cHunterSubActionBase", "_ActionGuideID", 0x9C)
            : -1;
        var flags = Flags.None;
        if (Starts(name, "cDodge") || Starts(name, "cDamage") || Starts(name, "cLandSmash") || name == "cMove"
            || Starts(name, "cAimWalk") || Starts(name, "cDash") || Starts(name, "cUseItem") || Starts(name, "cSlinger"))
            flags |= Flags.NonAttack;
        if (Starts(name, "cSlinger") || Starts(name, "cCatchSlinger")) flags |= Flags.Slinger;
        if (Starts(name, "cShot") || Starts(name, "cShoot")) flags |= Flags.Shot;
        if (Starts(name, "cPorterRide")) flags |= Flags.PorterRide;
        if (name == "cNothing") flags |= Flags.Nothing;
        if (Starts(name, "cIdle") || Starts(name, "cMoveStop") || Starts(name, "cDown")) flags |= Flags.Passive;
        if (Starts(name, "cInsect")) flags |= Flags.Insect;
        return (guide, flags, name);
    }

    static bool Starts(string name, string prefix) => name.StartsWith(prefix, StringComparison.Ordinal);

    static ulong Action(ulong controller) =>
        controller != 0 ? Call("ace.cActionController", "get_CurrentAction()", controller) : 0;

    [UnmanagedCallersOnly]
    static int SetUpPre(int argc, nint* argv, nint* types, ulong returnAddress)
    {
        if (!s_active || argc < 2) return 0;
        try { SetUp((ulong)argv[1]); }
        catch (Exception e) { Log.Info("shell setup failed: " + e.Message); }
        return 0;
    }

    [UnmanagedCallersOnly]
    static int DestroyPre(int argc, nint* argv, nint* types, ulong returnAddress)
    {
        if (!s_active || argc < 2 || s_shells.IsEmpty) return 0;
        try
        {
            ulong gameObject = GameObjectOf((ulong)argv[1]);
            if (gameObject != 0 && s_shells.TryRemove(gameObject, out var shell) && shell.Bubble) Interlocked.Decrement(ref s_bubbles);
        }
        catch (Exception e) { Log.Info("shell destroy failed: " + e.Message); }
        return 0;
    }

    // remembers which attack launched each of the hunter's shells, child shells inherit it
    static void SetUp(ulong shell)
    {
        ulong owner = s_owner;
        if (owner == 0 || shell == 0 || s_shells.Count >= MaxShells) return;
        bool mine = *(ulong*)(shell + (ulong)s_shellOwner) == owner;
        if (!mine && s_shells.IsEmpty) return;
        uint hash = *(uint*)(shell + (ulong)s_nameHash);
        ulong parent = *(ulong*)(shell + (ulong)s_parentShell);
        Shell entry;
        if (mine && s_weapon == Glaive && IsMarkShot(hash)) entry = new Shell(Act(MarkShotGuide, 0), false);
        else if (parent != 0 && !s_shells.IsEmpty && s_shells.TryGetValue(GameObjectOf(parent), out entry)) { }
        else if (!mine) return;
        else entry = HornShell(hash) ?? LongSwordShell() ?? new Shell(Launch(), false);
        ulong gameObject = GameObjectOf(shell);
        if (gameObject == 0) return;
        if (s_shells.TryGetValue(gameObject, out var old) && old.Bubble) Interlocked.Decrement(ref s_bubbles);
        s_shells[gameObject] = entry;
        if (entry.Bubble) Interlocked.Increment(ref s_bubbles);
    }

    static ulong GameObjectOf(ulong component) => Call("via.Component", "get_GameObject()", component);
}
