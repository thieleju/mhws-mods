using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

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
static unsafe class HitTracker
{
    const int MaxQueued = 4096, MaxShells = 512, MaxForeign = 64, MaxObjects = 64;

    static readonly ConcurrentQueue<CapturedHit> s_hits = new();
    static readonly ConcurrentDictionary<nint, (int Guide, Flags Flags, string Name)> s_actionInfo = new();
    static readonly ConcurrentDictionary<nint, int> s_actionTypeOffsets = new();
    static readonly ConcurrentDictionary<ulong, Shell> s_shells = new();
    static readonly ConcurrentDictionary<ulong, bool> s_foreign = new();
    static readonly ConcurrentDictionary<ulong, bool> s_slingerObjects = new();
    static readonly GameMethod HitMark = new("app.cEnemyStockDamage.mcEnemyHitMarkManager", "playHitMarkEffect(app.cEnemyStockDamage.cCalcDamage, app.HitInfo)");
    static readonly GameMethod ShellSetUp = new("app.AppShell", "doOnSetUp()"), ShellDestroy = new("app.AppShell", "doOnDestroy()");
    static readonly GameMethod ActualAttackOwner = new("app.HitInfo", "getActualAttackOwner()");
    static readonly GameMethod MasterPlayer = new("app.PlayerManager", "getMasterPlayer()"), CharacterOf = new("app.cPlayerManageInfo", "get_Character()");
    static readonly GameMethod GameObject = new("via.Component", "get_GameObject()"), ObjectName = new("via.GameObject", "get_Name()");
    static readonly GameMethod BaseController = new("app.HunterCharacter", "get_BaseActionController()");
    static readonly GameMethod SubController = new("app.CharacterBase", "get_SubActionController()");
    static readonly GameMethod CurrentAction = new("ace.cActionController", "get_CurrentAction()");
    static readonly GameSingleton PlayerManager = new("app.PlayerManager");
    static readonly GameField AttackOwner = new("app.HitInfo", "<AttackOwner>k__BackingField", 0x70);
    static readonly GameField AttackData = new("app.HitInfo", "<AttackData>k__BackingField", 0xD0);
    static readonly GameField AttackObj = new("app.HitInfo", "<AttackObj>k__BackingField", 0x80);
    static readonly GameField FinalDamage = new("app.cEnemyStockDamage.cCalcDamage", "FinalDamage", 0x90);
    static readonly GameField PhysicalDamage = new("app.cEnemyStockDamage.cCalcDamage", "Physical", 0xA0);
    static readonly GameField ElementDamage = new("app.cEnemyStockDamage.cCalcDamage", "Element", 0x38);
    static readonly GameField ShellOwner = new("ace.ShellBase", "<ShellOwner>k__BackingField", 0x50);
    static readonly GameField ParentShell = new("ace.ShellBase", "<ParentShell>k__BackingField", 0x58);
    static readonly GameField NameHash = new("ace.ShellBase", "<NameHash>k__BackingField", 0x94);
    static readonly GameField BaseGuide = new("app.cHunterBaseActionBase", "_ActionGuideID", 0xE4);
    static readonly GameField SubGuide = new("app.cHunterSubActionBase", "_ActionGuideID", 0x9C);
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
    static int s_seen, s_mine;

    public static bool Active => s_active;

    public static void Sync(bool wanted)
    {
        if (wanted && s_hook == 0 && State == "off") Install();
        else if (!wanted && s_hook != 0) Uninstall();
    }

    static void Install()
    {
        if (!Sdk.Ready) return;
        if (HitMark.Handle == 0)
        {
            State = "hit marker method not found";
            Log.Info("damage breakdown disabled: " + State);
            return;
        }
        s_hook = Sdk.AddHook(HitMark.Handle, &Pre, &Post);
        if (ShellSetUp.Handle != 0 && ShellDestroy.Handle != 0)
        {
            s_setUpHook = Sdk.AddHook(ShellSetUp.Handle, &SetUpPre, &Post);
            s_destroyHook = Sdk.AddHook(ShellDestroy.Handle, &DestroyPre, &Post);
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
        Sdk.RemoveHook(HitMark.Handle, s_hook);
        s_hook = 0;
        if (s_setUpHook != 0) Sdk.RemoveHook(ShellSetUp.Handle, s_setUpHook);
        if (s_destroyHook != 0) Sdk.RemoveHook(ShellDestroy.Handle, s_destroyHook);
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
        ulong character = CharacterOf.On(MasterPlayer.On(PlayerManager.Get()));
        ulong gameObject = GameObject.On(character);
        if (gameObject != s_owner)
        {
            Log.Debug("damage breakdown owner: game object 0x" + gameObject.ToString("X"));
            s_foreign.Clear();
            s_slingerObjects.Clear();
        }
        s_character = character;
        s_controller = BaseController.On(character);
        s_subController = SubController.On(character);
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
        ulong attackOwner = AttackOwner.Get<ulong>(hit);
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
        float damage = FinalDamage.Get<float>(calc);
        if (!(damage > 0)) return;
        float physical = PhysicalDamage.Get<float>(calc);
        float element = ElementDamage.Get<float>(calc);
        ulong attack = AttackData.Get<ulong>(hit);
        // action type 0 is fixed damage, as My Hunt Report reads it
        int actionTypeOffset = attack != 0 ? ActionTypeOffset(Sdk.TypeOf((nint)attack)) : -1;
        bool isFixed = actionTypeOffset >= 0 && *(int*)(attack + (ulong)actionTypeOffset) == 0;
        var motion = MotionOf(AttackObj.Get<ulong>(hit), owner);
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
        string name = Sdk.ManagedString(ObjectName.Call(gameObject), 64) ?? "";
        slinger = name == "Tip" || name.StartsWith("SlingerShell", StringComparison.Ordinal);
        if (s_slingerObjects.Count < MaxObjects) s_slingerObjects.TryAdd(gameObject, slinger);
        return slinger;
    }

    static ulong ActualOwner(ulong hit)
    {
        return ActualAttackOwner.Call(hit);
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
        int guide = Sdk.IsDerivedFrom(type, "app.cHunterBaseActionBase") ? BaseGuide.Offset
            : Sdk.IsDerivedFrom(type, "app.cHunterSubActionBase") ? SubGuide.Offset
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
        CurrentAction.On(controller);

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
        bool mine = ShellOwner.Get<ulong>(shell) == owner;
        if (!mine && s_shells.IsEmpty) return;
        uint hash = NameHash.Get<uint>(shell);
        ulong parent = ParentShell.Get<ulong>(shell);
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

    static ulong GameObjectOf(ulong component) => GameObject.On(component);

    const int LongSword = 3, Horn = 5, Glaive = 10, Bow = 11, HeavyBowgun = 12, LightBowgun = 13;
    const int MarkShotGuide = -1726610048, HelmbreakerGuide = 1909693824, FocusStrikeGuide = -1840683648, CrimsonAura = 4;
    const uint EchoBubbleHash = 2691864323, EchoWaveHash = 824610146;

    static readonly Dictionary<int, int> CrimsonGuides = new() { [-1997082496] = 1927826048, [1472591744] = 850992256, [-1065507968] = -1171603968 };
    static readonly HashSet<string> InheritFrom = ["cAimAttackPre", "cAimAttackAirPre", "cPreDiveAttack", "cHit", "cWander"];
    static readonly HashSet<string> InheritTo = ["cHit", "cWander"];

    static volatile int s_weapon = -1;
    static ulong s_handling, s_insect;
    static readonly GameField HighFreq = new("app.cHunterWp05Handling", "_HighFreqSkill", 0x204);
    static readonly GameField ShellType = new("app.cHunterWpGunHandling", "_ActionShellType", 0x194);
    static readonly GameField RapidShot = new("app.cHunterWp13Handling", "_IsRapidShotBoost", 0x238);
    static readonly GameField BottleItem = new("app.cHunterWp11Handling", "SelectedBottleItem", 0x1E0);
    static readonly GameField AuraLevel = new("app.cHunterWp03Handling", "<AuraLevel>k__BackingField", 0x1CC);
    static readonly GameField HelmbreakerPending = new("app.cHunterWp03Handling", "_IsKabutowariDelayHitSetup", 0x226);
    static readonly GameField FocusStrikePending = new("app.cHunterWp03Handling", "_IsWeakPointBreakDelayReserve", 0x225);
    static readonly GameField InsectController = new("app.Wp10Insect", "_ActionController", 0xE8);
    static readonly GameMethod WeaponType = new("app.HunterCharacter", "get_WeaponType()");
    static readonly GameMethod WeaponHandling = new("app.HunterCharacter", "get_WeaponHandling()");
    static readonly GameMethod Insect = new("app.HunterCharacter", "get_Wp10Insect()");
    static readonly GameMethod BottleType = new("app.cHunterWp11Handling", "get_BottleType()");
    static readonly GameMethod AmmoItem = new("app.WeaponGunDef", "getItemIDFromShellType(System.Int32)");

    // weapon and handling only change at camp or the item box, once per second is enough
    static void ResolveWeapon(ulong character)
    {
        int weapon = character != 0 ? (int)(WeaponType.TryCall(character) ?? ulong.MaxValue) : -1;
        ulong handling = WeaponHandling.On(character);
        string expected = weapon switch
        {
            LongSword => "app.cHunterWp03Handling",
            Horn => "app.cHunterWp05Handling",
            Glaive => "app.cHunterWp10Handling",
            Bow => "app.cHunterWp11Handling",
            HeavyBowgun => "app.cHunterWp12Handling",
            LightBowgun => "app.cHunterWp13Handling",
            _ => null,
        };
        if (handling != 0 && expected != null && !Sdk.IsDerivedFrom(Sdk.TypeOf((nint)handling), expected)) handling = 0;
        s_handling = handling;
        s_insect = weapon == Glaive ? Insect.On(character) : 0;
        if (weapon != s_weapon) ClearKinsect();
        s_weapon = weapon;
    }

    static bool IsMarkShot(uint hash) => hash is 729186967 or 509541477 or 2205688478 or 1292422029;

    static Shell? HornShell(uint hash)
    {
        if (hash == EchoBubbleHash) return new Shell(default, true);
        if (hash != EchoWaveHash || s_weapon != Horn || s_handling == 0) return null;
        int highFreq = HighFreq.Get<int>(s_handling);
        return highFreq > 0 ? new Shell(new MotionKey(MotionKind.EchoWave, highFreq, 0) { Weapon = Horn }, false) : null;
    }

    // helmbreaker and focus strike hits land after the attack is over
    static Shell? LongSwordShell()
    {
        if (s_weapon != LongSword || s_handling == 0) return null;
        if (HelmbreakerPending.Get<bool>(s_handling)) return new Shell(Act(HelmbreakerGuide, 0), false);
        if (FocusStrikePending.Get<bool>(s_handling)) return new Shell(Act(FocusStrikeGuide, 0), false);
        return null;
    }

    static MotionKey Crimson(MotionKey motion)
    {
        if (s_weapon != LongSword || s_handling == 0 || motion.Kind != MotionKind.Action) return motion;
        if (!CrimsonGuides.TryGetValue(motion.Guide, out int crimson)) return motion;
        return AuraLevel.Get<int>(s_handling) == CrimsonAura ? motion with { Guide = crimson } : motion;
    }

    // the attack that fired a shell, with the ammo or coating that was loaded
    static MotionKey Launch()
    {
        var motion = Current(false);
        if (motion.Kind != MotionKind.Action || s_handling == 0) return motion;
        if (s_weapon is HeavyBowgun or LightBowgun)
        {
            int item = (int)AmmoItem.Static([ShellType.Get<int>(s_handling)]);
            if (item <= 0) return motion;
            bool rapid = s_weapon == LightBowgun && RapidShot.Get<bool>(s_handling);
            return motion with { Item = item, Role = rapid ? ItemRole.RapidAmmo : ItemRole.Ammo };
        }
        if (s_weapon == Bow)
        {
            int bottle = (int)BottleType.Call(s_handling);
            int item = bottle > 0 ? BottleItem.Get<int>(s_handling) : 0;
            if (item > 0) return motion with { Item = item, Role = ItemRole.Coating };
        }
        return motion;
    }

    static ulong s_insectSeen, s_insectObject;
    static nint s_insectClass, s_knownType;
    static int s_knownGuide = -1;
    static MotionKey? s_insectTrigger, s_glaiveLast;

    static void ClearKinsect()
    {
        s_insectSeen = s_insectObject = 0;
        s_insectClass = s_knownType = 0;
        s_knownGuide = -1;
        s_insectTrigger = s_glaiveLast = null;
    }

    // the kinsect attacks on its own, its hits count for the attack that sent it out
    static void TrackKinsect()
    {
        var (guide, type, flags) = Describe(Action(s_controller));
        var (subGuide, subType, subFlags) = Describe(Action(s_subController));
        TrackGlaiveBase(guide, type, flags);
        ulong insect = s_insect;
        ulong action = insect != 0 ? Action(InsectController.Get<ulong>(insect)) : 0;
        nint insectClass = action != 0 ? Sdk.TypeOf((nint)action) : 0;
        if (insectClass == 0)
        {
            s_insectSeen = 0;
            return;
        }
        bool seen = s_insectSeen == insect;
        if (seen && s_insectClass == insectClass) return;
        string name = ClassName(insectClass);
        MotionKey? trigger = null;
        if (seen)
        {
            if (InheritFrom.Contains(ClassName(s_insectClass)) || InheritTo.Contains(name)) trigger = s_insectTrigger;
            else if (name == "cAutoAttack") trigger = Act(MarkShotGuide, 0);
            else if (type != 0 && subType != 0)
            {
                if ((subFlags & Flags.Insect) != 0) trigger = Act(subGuide, subType);
                else if (IsAttack(flags)) trigger = Act(guide, type);
                else trigger = s_glaiveLast;
            }
        }
        if (s_insectSeen != insect) s_insectObject = GameObjectOf(insect);
        s_insectSeen = insect;
        s_insectClass = insectClass;
        s_insectTrigger = trigger;
    }

    static bool IsAttack(Flags flags) => (flags & (Flags.NonAttack | Flags.Passive)) == 0;

    static void TrackGlaiveBase(int guide, nint type, Flags flags)
    {
        if (type == 0) return;
        bool changed = s_knownType != type || s_knownGuide != -1 && guide != -1 && s_knownGuide != guide;
        if (!changed)
        {
            if (s_knownGuide == -1 && guide != -1)
            {
                s_knownGuide = guide;
                if (s_glaiveLast is { } last && last.Type == type && last.Guide == -1) s_glaiveLast = last with { Guide = guide };
            }
            return;
        }
        s_knownType = type;
        s_knownGuide = guide;
        if (IsAttack(flags)) s_glaiveLast = Act(guide, type);
    }
}
