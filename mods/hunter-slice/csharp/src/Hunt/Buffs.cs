using System.Collections.Generic;

namespace HunterSlice;

// buff tables from HunterPie's Wilds AbnormalityData.xml, offsets relative to the address map's abnormality pointers
static class Buffs
{
    public static readonly (int Offset, string Name, bool HasMax)[] Consumables =
    [
        (0x10, "Wiggly Litchy", false),
        (0x14, "Might Seed", true),
        (0x1C, "Might Pill", true),
        (0x24, "Demon Ammo", false),
        (0x30, "Demon Powder", true),
        (0x38, "Adamant Seed", true),
        (0x40, "Adamant Pill", true),
        (0x48, "Armor Ammo", false),
        (0x54, "Hardshell Powder", true),
        (0x5C, "Dash Juice", true),
        (0x64, "Natural Healing", true),
        (0x6C, "Hot Drink", true),
        (0x74, "Cool Drink", true),
        (0x7C, "Demondrug", true),
        (0x88, "Mega Demondrug", true),
        (0x94, "Armorskin", true),
        (0xA0, "Mega Armorskin", true),
    ];

    public static readonly (int Index, string Name)[] Songs =
    [
        (1, "Self-Improvement"), (2, "Health Rec."), (3, "Health Rec. (M)"), (4, "Health Rec. (L)"),
        (5, "Health Rec. (S) + Antidote"), (6, "Health Rec. (L) + Antidote"), (7, "Recovery Speed (S)"), (8, "Recovery Speed (L)"),
        (9, "Stamina Use Reduced"), (10, "Stamina Use Reduced (L)"), (11, "Attack Up"), (12, "Attack Up (L)"),
        (13, "Elemental Attack Up"), (14, "Abnormal Status Atk. Up (S)"), (15, "Defense Up"), (16, "Defense Up (L)"),
        (17, "Divine Protection"), (18, "Fire Res. Up"), (19, "Fire Res. Up (L)"), (20, "Water Res. Up"),
        (21, "Water Res. Up (L)"), (22, "Thunder Res. Up"), (23, "Thunder Res. Up (L)"), (24, "Ice Res. Up"),
        (25, "Ice Res. Up (L)"), (26, "Dragon Res. Up"), (27, "Dragon Res. Up (L)"), (28, "Earplugs (S)"),
        (29, "Earplugs (L)"), (30, "Tremors Negated"), (31, "Paralysis Negated"), (32, "Stun Negated"),
        (33, "Wind Pressure Negated"), (34, "All Wind Pressure Negated"), (36, "Env. Damage Negated"), (37, "Knockback Negated"),
        (38, "All Ailments Negated"), (39, "Blights Negated"), (42, "Attack and Def. Up"), (43, "Affinity Up"),
        (44, "Tool Use Drain Red."), (45, "Tool Use Drain Red. (L)"), (46, "Sonic Barrier"),
        (53, "Echo Bubble Evasion & Speed Up"), (54, "Echo Bubble Health Regen"), (55, "Echo Bubble Stamina Regen"),
        (56, "Echo Bubble Attack & Affinity Up"), (57, "Echo Bubble Defense & Res Up"), (58, "Echo Bubble Ailments Negated"),
    ];

    public static readonly (int Index, string Name)[] PalicoSongs =
    [
        (1, "Song o' Purrtection"), (2, "Song o' Purrtection (L)"), (4, "Song o' Power"), (5, "Song o' Power (L)"),
    ];

    public static readonly (int Offset, string Name, int DependsOn, int WithValue)[] TimedSkills =
    [
        (0x20, "Protective Polish", 0, 0),
        (0x28, "Jin Dahaad's Revolt", 0, 0),
        (0x30, "Elemental Absorption", 0, 0),
        (0x38, "Convert Element", 0, 0),
        (0x40, "Doshaguma's Might", 0, 0),
        (0x48, "Xu Wu's Vigor", 0, 0),
        (0x50, "Latent Power", 0, 0),
        (0x58, "Guardian's Pulse", 0, 0),
        (0x60, "Burst", 0, 0),
        (0x68, "Guardian's Protection", 0, 0),
        (0x80, "Offensive Guard", 0, 0),
        (0x88, "War Cry I", 0x1C, 1077936128),
        (0x88, "War Cry II", 0x1C, 1086324736),
        (0xC8, "Critical Draw", 0, 0),
        (0xD8, "Buttery Leathercraft", 0, 0),
        (0xE0, "Counterstrike", 0, 0),
        (0xE8, "Coalescence", 0, 0),
        (0xF0, "Uth Duna's Cover", 0, 0),
        (0xF8, "Ambush", 0, 0),
        (0x108, "Adrenaline Rush", 0, 0),
        (0x110, "Leviathan's Fury", 0, 0),
        (0x118, "Power Stone", 0, 0),
        (0x120, "Darkside", 0, 0),
    ];

    public static readonly (string Field, int Fallback, string Name)[] FlagSkills =
    [
        ("_IsActiveChallenger", 0x1C0, "Agitator"),
        ("_IsActiveFullCharge", 0x1BF, "Peak Performance"),
        ("_IsActiveKonshin", 0x1BB, "Maximum Might"),
    ];

    public static readonly (int Index, int Offset, string Name, int DependsOn, int WithValue)[] Debuffs =
    [
        (0, 0x40, "Poison", 0, 0),
        (1, 0x38, "Stench", 0, 0),
        (2, 0x48, "Blastblight", 0, 0),
        (3, 0x38, "Bleed", 0, 0),
        (4, 0x38, "Defense Down", 0, 0),
        (5, 0x3C, "The Frenzy", 0x38, 1),
        (6, 0x38, "Stun", 0, 0),
        (7, 0x38, "Paralysis", 0, 0),
        (8, 0x38, "Sleep", 0, 0),
        (9, 0x38, "Webbed", 0, 0),
        (10, 0x38, "Frozen", 0, 0),
        (11, 0x38, "Fireblight", 0, 0),
        (12, 0x38, "Thunderblight", 0, 0),
        (13, 0x38, "Waterblight", 0, 0),
        (14, 0x38, "Iceblight", 0, 0),
        (15, 0x38, "Dragonblight", 0, 0),
        (16, 0x40, "Minor Bubbleblight", 0x38, 1),
        (16, 0x40, "Major Bubbleblight", 0x38, 2),
    ];

    static readonly Dictionary<string, int> s_flagOffsets = [];

    public static int FlagOffset(string field, int fallback)
    {
        if (!s_flagOffsets.TryGetValue(field, out int offset))
            s_flagOffsets[field] = offset = Sdk.FieldOffset("app.cHunterSkillParamInfo", field, fallback);
        return offset;
    }

    public static readonly string[] Groups = ["Skills", "Items", "Songs", "Debuffs"];
}
