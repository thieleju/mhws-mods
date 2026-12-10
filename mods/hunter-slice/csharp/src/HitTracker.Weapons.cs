using System.Collections.Generic;

namespace HunterSlice;

// weapon specific attribution, taken over from My Hunt Report
static unsafe partial class HitTracker
{
    const int LongSword = 3, Horn = 5, Glaive = 10, Bow = 11, HeavyBowgun = 12, LightBowgun = 13;
    const int MarkShotGuide = -1726610048, HelmbreakerGuide = 1909693824, FocusStrikeGuide = -1840683648, CrimsonAura = 4;
    const uint EchoBubbleHash = 2691864323, EchoWaveHash = 824610146;

    static readonly Dictionary<int, int> CrimsonGuides = new() { [-1997082496] = 1927826048, [1472591744] = 850992256, [-1065507968] = -1171603968 };
    static readonly HashSet<string> InheritFrom = ["cAimAttackPre", "cAimAttackAirPre", "cPreDiveAttack", "cHit", "cWander"];
    static readonly HashSet<string> InheritTo = ["cHit", "cWander"];

    static volatile int s_weapon = -1;
    static ulong s_handling, s_insect;
    static int s_highFreq, s_shellType, s_rapid, s_bottleItem, s_aura, s_helmbreaker, s_focusStrike, s_insectController;

    static void InstallWeapons()
    {
        s_highFreq = Sdk.FieldOffset("app.cHunterWp05Handling", "_HighFreqSkill", 0x204);
        s_shellType = Sdk.FieldOffset("app.cHunterWpGunHandling", "_ActionShellType", 0x194);
        s_rapid = Sdk.FieldOffset("app.cHunterWp13Handling", "_IsRapidShotBoost", 0x238);
        s_bottleItem = Sdk.FieldOffset("app.cHunterWp11Handling", "SelectedBottleItem", 0x1E0);
        s_aura = Sdk.FieldOffset("app.cHunterWp03Handling", "<AuraLevel>k__BackingField", 0x1CC);
        s_helmbreaker = Sdk.FieldOffset("app.cHunterWp03Handling", "_IsKabutowariDelayHitSetup", 0x226);
        s_focusStrike = Sdk.FieldOffset("app.cHunterWp03Handling", "_IsWeakPointBreakDelayReserve", 0x225);
        s_insectController = Sdk.FieldOffset("app.Wp10Insect", "_ActionController", 0xE8);
    }

    // weapon and handling only change at camp or the item box, once per second is enough
    static void ResolveWeapon(ulong character)
    {
        int weapon = character != 0 ? (int)(CallValue("app.HunterCharacter", "get_WeaponType()", character) ?? ulong.MaxValue) : -1;
        ulong handling = character != 0 ? Call("app.HunterCharacter", "get_WeaponHandling()", character) : 0;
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
        s_insect = weapon == Glaive && character != 0 ? Call("app.HunterCharacter", "get_Wp10Insect()", character) : 0;
        if (weapon != s_weapon) ClearKinsect();
        s_weapon = weapon;
    }

    static ulong? CallValue(string type, string signature, ulong self)
    {
        nint method = Sdk.CachedMethod(type, signature);
        return method == 0 ? null : Sdk.Invoke(method, (nint)self, []);
    }

    static bool IsMarkShot(uint hash) => hash is 729186967 or 509541477 or 2205688478 or 1292422029;

    static Shell? HornShell(uint hash)
    {
        if (hash == EchoBubbleHash) return new Shell(default, true);
        if (hash != EchoWaveHash || s_weapon != Horn || s_handling == 0) return null;
        int highFreq = *(int*)(s_handling + (ulong)s_highFreq);
        return highFreq > 0 ? new Shell(new MotionKey(MotionKind.EchoWave, highFreq, 0) { Weapon = Horn }, false) : null;
    }

    // helmbreaker and focus strike hits land after the attack is over
    static Shell? LongSwordShell()
    {
        if (s_weapon != LongSword || s_handling == 0) return null;
        if (*(byte*)(s_handling + (ulong)s_helmbreaker) != 0) return new Shell(Act(HelmbreakerGuide, 0), false);
        if (*(byte*)(s_handling + (ulong)s_focusStrike) != 0) return new Shell(Act(FocusStrikeGuide, 0), false);
        return null;
    }

    static MotionKey Crimson(MotionKey motion)
    {
        if (s_weapon != LongSword || s_handling == 0 || motion.Kind != MotionKind.Action) return motion;
        if (!CrimsonGuides.TryGetValue(motion.Guide, out int crimson)) return motion;
        return *(int*)(s_handling + (ulong)s_aura) == CrimsonAura ? motion with { Guide = crimson } : motion;
    }

    // the attack that fired a shell, with the ammo or coating that was loaded
    static MotionKey Launch()
    {
        var motion = Current(false);
        if (motion.Kind != MotionKind.Action || s_handling == 0) return motion;
        if (s_weapon is HeavyBowgun or LightBowgun)
        {
            int shellType = *(int*)(s_handling + (ulong)s_shellType);
            nint method = Sdk.CachedMethod("app.WeaponGunDef", "getItemIDFromShellType(System.Int32)");
            int item = method != 0 ? (int)(Sdk.Invoke(method, 0, [shellType]) ?? 0) : 0;
            if (item <= 0) return motion;
            bool rapid = s_weapon == LightBowgun && *(byte*)(s_handling + (ulong)s_rapid) != 0;
            return motion with { Item = item, Role = rapid ? ItemRole.RapidAmmo : ItemRole.Ammo };
        }
        if (s_weapon == Bow)
        {
            int bottle = (int)(CallValue("app.cHunterWp11Handling", "get_BottleType()", s_handling) ?? 0);
            int item = bottle > 0 ? *(int*)(s_handling + (ulong)s_bottleItem) : 0;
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
        ulong action = insect != 0 ? Action(*(ulong*)(insect + (ulong)s_insectController)) : 0;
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
