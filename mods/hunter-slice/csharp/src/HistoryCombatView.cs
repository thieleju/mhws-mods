using System;
using System.Collections.Generic;
using System.Numerics;
using Hexa.NET.ImGui;
using static HunterSlice.Theme;

namespace HunterSlice;

// "Damage breakdown" and "Buffs & skills" tabs, and the buff lanes under the damage graph
static partial class HistoryWindow
{
    const float LaneHeight = 4, LaneStep = 6, BuffRowHeight = 20, BuffNameWidth = 200, BuffUptimeWidth = 56;
    const int CollapsedMotions = 12;
    const uint PhysicalColor = Accent, ElementColor = Red, FixedColor = 0xFFE87CB0, OtherColor = Gray;

    static bool s_allMotions;
    static readonly HashSet<string> NotChartBuffs = ["Hot Drink", "Cool Drink"];

    static uint GroupColor(string group) => group switch
    {
        "Items" => Accent,
        "Songs" => 0xFFDB7DC7,
        "Skills" => 0xFFB4C34F,
        "Debuffs" => Red,
        _ => Gray,
    };

    static bool ActiveAt(BuffStat buff, double time)
    {
        var s = buff.Segments;
        for (int i = 0; i + 1 < s.Length; i += 2)
        {
            if (time >= s[i] && time <= s[i + 1]) return true;
        }
        return false;
    }

    static BuffStat[] ChartBuffs(CombatStats combat, double duration)
    {
        if (combat == null) return [];
        var list = combat.Buffs.FindAll(b => b.Group != "Debuffs" && !NotChartBuffs.Contains(b.Name));
        list.Sort((a, b) => a.Group != b.Group
            ? Array.IndexOf(Buffs.Groups, a.Group).CompareTo(Array.IndexOf(Buffs.Groups, b.Group))
            : b.Uptime(duration).CompareTo(a.Uptime(duration)));
        return [.. list];
    }

    static bool NoCombat(HuntDetail detail)
    {
        if (detail == null)
        {
            Colored("Loading...", Hint);
            return true;
        }
        if (detail.Combat != null) return false;
        ImGui.PushTextWrapPos(0);
        Colored("Not recorded for this hunt. Your damage breakdown and buffs are recorded for hunts from now on "
            + "(Developer options: Record damage breakdown and buffs).", Hint);
        ImGui.PopTextWrapPos();
        return true;
    }

    static void DrawBreakdown(HuntRecord r, HuntDetail detail)
    {
        if (NoCombat(detail)) return;
        var c = detail.Combat;
        var me = Array.Find(r.Players, p => p.IsUser);
        double captured = c.Physical + c.Element + c.Fixed;
        double total = Math.Max(captured, me?.Damage ?? 0);
        double other = total - captured;

        ImGui.Spacing();
        Title("Damage breakdown", 16);
        string summary = Number(total) + " damage, " + c.Hits.ToString(Invariant) + " hits";
        ImGui.SameLine(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(summary).X);
        Colored(summary, Hint);

        var parts = new (string Label, double Value, uint Color, string Tip)[]
        {
            ("Physical", c.Physical, PhysicalColor, "raw damage of your attacks"),
            ("Element", c.Element, ElementColor, "elemental damage of your attacks"),
            ("Fixed", c.Fixed, FixedColor, "damage that ignores hitzones, like some shots and explosions"),
            ("Status & other", other, OtherColor, "poison, blast, skill procs and anything without a hit marker"),
        };
        StackedBar(parts, total);
        ImGui.Spacing();
        foreach (var (label, value, color, tip) in parts)
        {
            var dl = ImGui.GetWindowDrawList();
            var pos = ImGui.GetCursorScreenPos();
            float line = ImGui.GetTextLineHeight();
            dl.AddRectFilled(pos + new Vector2(0, line / 2 - 5), pos + new Vector2(10, line / 2 + 5), color, 2);
            ImGui.Dummy(new Vector2(14, line));
            ImGui.SameLine();
            ImGui.TextUnformatted(label);
            ImGui.SameLine();
            Colored(Number(value) + "  " + Percent(value, total), Hint);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
            ImGui.SameLine(0, 28);
        }
        ImGui.NewLine();
        ImGui.Spacing();
        ImGui.Spacing();
        DrawMotions(c, total);
    }

    static void StackedBar((string Label, double Value, uint Color, string Tip)[] parts, double total)
    {
        const float height = 8, gap = 3;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos() + new Vector2(0, 8);
        float width = ImGui.GetContentRegionAvail().X;
        int shown = 0;
        foreach (var part in parts) if (part.Value > 0) shown++;
        float usable = width - gap * Math.Max(0, shown - 1);
        float x = pos.X;
        string hover = null;
        var mouse = ImGui.GetMousePos();
        foreach (var (label, value, color, _) in parts)
        {
            if (total <= 0 || value <= 0) continue;
            float w = Math.Max(height, (float)(value / total) * usable);
            dl.AddRectFilled(new Vector2(x, pos.Y), new Vector2(x + w, pos.Y + height), color, height / 2);
            if (mouse.X >= x && mouse.X < x + w + gap && mouse.Y >= pos.Y - 6 && mouse.Y < pos.Y + height + 6)
                hover = label + ": " + Number(value) + " (" + Percent(value, total) + ")";
            x += w + gap;
        }
        if (shown == 0) dl.AddRectFilled(pos, pos + new Vector2(width, height), Surface, height / 2);
        ImGui.Dummy(new Vector2(width, height + 12));
        if (hover != null && ImGui.IsItemHovered()) ImGui.SetTooltip(hover);
    }

    sealed record MotionRow(string Name, int Hits, double Damage, double Max);

    static CombatStats s_rowsFor;
    static int s_rowsVersion = -1;
    static List<MotionRow> s_rows = [];

    // attacks that resolve to the same name are one row, as in My Hunt Report
    static List<MotionRow> MotionRows(CombatStats c)
    {
        if (s_rowsFor == c && s_rowsVersion == MotionNames.Version) return s_rows;
        s_rowsFor = c;
        s_rowsVersion = MotionNames.Version;
        var byName = new Dictionary<string, (int Hits, double Damage, double Max)>();
        foreach (var m in c.Motions)
        {
            string name = MotionName(m, c.Motions);
            byName.TryGetValue(name, out var row);
            byName[name] = (row.Hits + m.Hits, row.Damage + m.Damage, Math.Max(row.Max, m.Max));
        }
        s_rows = [];
        foreach (var (name, row) in byName) s_rows.Add(new MotionRow(name, row.Hits, row.Damage, row.Max));
        s_rows.Sort((a, b) => b.Damage.CompareTo(a.Damage));
        return s_rows;
    }

    static void DrawMotions(CombatStats c, double total)
    {
        Title("Damage by attack", 16);
        if (c.Motions.Count == 0)
        {
            Colored("No hits were recorded.", Hint);
            return;
        }
        var rows = MotionRows(c);
        BeginCard();
        if (ImGui.BeginTable("motions", 6, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX))
        {
            ImGui.TableSetupColumn("Attack", ImGuiTableColumnFlags.WidthStretch, 1.3f);
            ImGui.TableSetupColumn("Damage", ImGuiTableColumnFlags.WidthStretch, 1.4f);
            ImGui.TableSetupColumn("Hits", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Avg", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Max", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Share", ImGuiTableColumnFlags.WidthFixed);
            HeaderRow(("Attack", false), ("Damage", false), ("Hits", true), ("Avg", true), ("Max", true), ("Share", true));

            double top = Math.Max(1, rows[0].Damage);
            int count = s_allMotions ? rows.Count : Math.Min(CollapsedMotions, rows.Count);
            var dl = ImGui.GetWindowDrawList();
            for (int i = 0; i < count; i++)
            {
                var m = rows[i];
                ImGui.TableNextRow(ImGuiTableRowFlags.None, RowHeight);
                ImGui.TableNextColumn();
                Cell(m.Name);
                ImGui.TableNextColumn();
                var pos = ImGui.GetCursorScreenPos();
                float rowTop = RowTop();
                float bar = Math.Max(3, ImGui.GetContentRegionAvail().X * (float)(m.Damage / top));
                dl.AddRectFilled(new Vector2(pos.X, rowTop + BarInset), new Vector2(pos.X + bar, rowTop + RowHeight - BarInset), Alpha(PhysicalColor, 0x4D), 4);
                ImGui.SetCursorScreenPos(pos + new Vector2(10, 0));
                Cell(Number(m.Damage));
                ImGui.TableNextColumn();
                CellRight(m.Hits.ToString(Invariant));
                ImGui.TableNextColumn();
                CellRight(m.Hits > 0 ? (m.Damage / m.Hits).ToString("F0", Invariant) : "-");
                ImGui.TableNextColumn();
                CellRight(Number(m.Max));
                ImGui.TableNextColumn();
                CellRight(Percent(m.Damage, total));
            }
            ImGui.EndTable();
        }
        EndCard();
        if (rows.Count > CollapsedMotions)
        {
            if (ImGui.Button(s_allMotions ? "Show fewer" : "Show all " + rows.Count.ToString(Invariant))) s_allMotions = !s_allMotions;
        }
    }

    static readonly string[] SiblingSuffixes = ["Land", "NoCombo", "WeakHit", "Front", "Back", "Left", "Right", "Loop", "End"];

    const int LightBowgun = 13;

    // the same naming and fallbacks My Hunt Report uses
    static string MotionName(MotionStat m, List<MotionStat> all)
    {
        switch (m.Kind)
        {
            case MotionKind.Slinger: return "Slinger";
            case MotionKind.Kinsect: return "Kinsect";
            case MotionKind.EchoWave: return MotionNames.EchoWave(m.Guide);
        }
        string type = m.Type ?? "";
        int special = m.Weapon == LightBowgun ? type switch { "cCatchAmmoShoot" => 1, "cSetBomb" => 0, _ => -1 } : -1;
        if (special >= 0 && MotionNames.SpecialAmmo(special) is string ammo) return ammo;
        if (m.Role is ItemRole.Ammo or ItemRole.RapidAmmo)
        {
            string item = MotionNames.Item(m.Item);
            if (type.Contains("Variable") || type.Contains("StepDodge")) return item + " - " + ActionName(m, all, true);
            return m.Role == ItemRole.RapidAmmo ? item + " Rapid fire" : item;
        }
        string name = ActionName(m, all, true);
        return m.Role == ItemRole.Coating ? name + " [" + MotionNames.Item(m.Item) + "]" : name;
    }

    static string ActionName(MotionStat m, List<MotionStat> all, bool siblings)
    {
        string name = MotionNames.Name(m.Guide) ?? MotionNames.Name(m.SubGuide);
        if (name != null) return name;
        string type = m.Type ?? "";
        if (type.StartsWith("cPorterRide")) return "Mounted attack";
        if (type.StartsWith("cDamageCatch")) return "Pinned struggle";
        if (type.StartsWith("cBattleRide")) return "Mounting attack";
        if (siblings)
        {
            foreach (string suffix in SiblingSuffixes)
            {
                if (!type.EndsWith(suffix) || type.Length == suffix.Length) continue;
                string sibling = type[..^suffix.Length];
                foreach (var other in all)
                {
                    if (other.Type != sibling || other.Kind != MotionKind.Action) continue;
                    string found = ActionName(other, all, false);
                    if (found != OtherAction) return found;
                }
                break;
            }
        }
        return OtherAction;
    }

    const string OtherAction = "Other action";

    static void DrawBuffs(HuntRecord r, HuntDetail detail)
    {
        if (NoCombat(detail)) return;
        var buffs = detail.Combat.Buffs;
        ImGui.Spacing();
        if (buffs.Count == 0)
        {
            Colored("None of your buffs, skills or ailments were active in this hunt.", Hint);
            return;
        }
        double duration = Math.Max(1, r.Duration);
        var dl = ImGui.GetWindowDrawList();
        float width = ImGui.GetContentRegionAvail().X;
        var origin = ImGui.GetCursorScreenPos();
        float barX = origin.X + BuffNameWidth, barW = width - BuffNameWidth - BuffUptimeWidth - 8;
        if (barW < 60) return;
        float X(double t) => barX + (float)(Math.Clamp(t, 0, duration) / duration) * barW;

        float line = ImGui.GetTextLineHeight();
        double step = NiceTimeStep(duration);
        for (double t = 0; t <= duration + 0.01; t += step)
        {
            string label = Duration(t);
            float w = ImGui.CalcTextSize(label).X;
            dl.AddText(new Vector2(Math.Clamp(X(t) - w / 2, barX - w / 2, barX + barW - w), origin.Y), Hint, label);
        }
        dl.AddText(new Vector2(barX + barW + 8, origin.Y), Hint, "Uptime");
        ImGui.Dummy(new Vector2(width, line + 4));
        float top = ImGui.GetCursorScreenPos().Y;

        var mouse = ImGui.GetMousePos();
        bool overBars = ImGui.IsWindowHovered() && mouse.X >= barX && mouse.X <= barX + barW;
        double time = (mouse.X - barX) / barW * duration;
        var active = new List<BuffStat>();

        foreach (string group in Buffs.Groups)
        {
            var rows = buffs.FindAll(b => b.Group == group);
            if (rows.Count == 0) continue;
            rows.Sort((a, b) => b.Uptime(duration).CompareTo(a.Uptime(duration)));
            WithFont(Overlay.MediumFont, 12, () => Colored(group.ToUpperInvariant(), Hint));
            uint color = GroupColor(group);
            foreach (var b in rows)
            {
                var pos = ImGui.GetCursorScreenPos();
                float y0 = pos.Y + 3, y1 = pos.Y + BuffRowHeight - 3;
                dl.AddText(new Vector2(pos.X + 10, pos.Y + (BuffRowHeight - line) / 2), ImGui.GetColorU32(ImGuiCol.Text), Fit(b.Name, BuffNameWidth - 16));
                dl.AddRectFilled(new Vector2(barX, y0), new Vector2(barX + barW, y1), ImGui.GetColorU32(ImGuiCol.FrameBg), 3);
                for (int i = 0; i + 1 < b.Segments.Length; i += 2)
                    dl.AddRectFilled(new Vector2(X(b.Segments[i]), y0), new Vector2(Math.Max(X(b.Segments[i + 1]), X(b.Segments[i]) + 2), y1), color, 2);
                dl.AddText(new Vector2(barX + barW + 8, pos.Y + (BuffRowHeight - line) / 2), Hint, Percent(b.Uptime(duration), 1));
                ImGui.Dummy(new Vector2(width, BuffRowHeight));
                if (overBars && ActiveAt(b, time)) active.Add(b);
            }
            ImGui.Spacing();
        }

        float bottom = ImGui.GetCursorScreenPos().Y;
        if (!overBars || mouse.Y < top || mouse.Y > bottom) return;
        dl.AddLine(new Vector2(mouse.X, top), new Vector2(mouse.X, bottom), Hint);
        ImGui.BeginTooltip();
        Title(Duration(time), 15);
        foreach (var b in active) Colored(b.Name, GroupColor(b.Group));
        ImGui.EndTooltip();
    }

    static string Percent(double value, double total) =>
        (total > 0 ? value * 100 / total : 0).ToString("F1", Invariant) + " %";
}
