using System;
using System.Globalization;
using System.Numerics;
using Hexa.NET.ImGui;

namespace HunterSlice;

static class Settings
{
    const uint Hint = 0xFFB4B4B4, Bad = 0xFF5050FF, Warn = 0xFF22A5F6;
    const float ItemWidth = 220;
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    static readonly string[] DpsStrategies = ["RelativeToQuest", "RelativeToJoin", "RelativeToFirstHit"];
    static readonly string[] DpsStrategyLabels = ["Quest start", "Joining the quest (default)", "First hit"];
    static readonly string[] PlotStrategies = ["TotalDamage", "DamagePerSecond", "MovingAverageDamagePerSecond"];
    static readonly string[] PlotStrategyLabels = ["Total damage", "DPS (default)", "Moving average DPS"];
    static readonly string[] ColorLabels = ["You", "Player 1", "Player 2", "Player 3", "Player 4", "Support hunters (NPC)"];

    public static void Draw(Frame frame)
    {
        if (!ImGui.TreeNode("Hunter Slice"))
        {
            Backend.DebugRequested = false;
            return;
        }
        ImGui.PushID("hunter_slice");
        BeginBox();
        bool changed = Check("Enabled", ref Config.Enabled);
        if (Config.Enabled)
        {
            ImGui.SameLine();
            ImGui.Spacing();
            ImGui.SameLine();
            changed |= DrawPosition();
            DrawStatus(frame);
            ImGui.Spacing();
            changed |= DrawVisibility();
            ImGui.Spacing();
            changed |= DrawContent();
            ImGui.Spacing();
            DrawHistoryButton();
            changed |= DrawAppearance();
            changed |= DrawDeveloperOptions(frame);
        }
        else
        {
            Backend.DebugRequested = false;
            DrawHistoryButton();
        }
        EndBox();
        ImGui.PopID();
        ImGui.TreePop();
        if (changed) Config.MarkChanged();
    }

    static void DrawHistoryButton()
    {
        int count = History.Records.Length;
        string label = HistoryWindow.Open ? "Close hunt history" : "Hunt history (" + count.ToString(Invariant) + ")";
        if (ImGui.Button(label + "###history")) HistoryWindow.Open = !HistoryWindow.Open;
        Tooltip("your finished quests with damage, carts, hunters and a damage graph");
    }

    const float BoxPadding = 8;

    static void BeginBox()
    {
        ImGui.BeginGroup();
        ImGui.Spacing();
        ImGui.Indent(BoxPadding);
    }

    static void EndBox()
    {
        ImGui.Unindent(BoxPadding);
        ImGui.Spacing();
        ImGui.EndGroup();
        float grow = BoxPadding / 2;
        var min = ImGui.GetItemRectMin() - new Vector2(grow, grow);
        var max = ImGui.GetItemRectMax() + new Vector2(grow, grow);
        ImGui.GetWindowDrawList().AddRect(min, max, ImGui.GetColorU32(ImGuiCol.Border), ImGui.GetStyle().FrameRounding,
            ImDrawFlags.RoundCornersAll, 1f);
    }

    static void Colored(string text, uint color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    static void Tooltip(string text)
    {
        if (!ImGui.IsItemHovered()) return;
        ImGui.BeginTooltip();
        ImGui.TextUnformatted(text);
        ImGui.EndTooltip();
    }

    static bool Check(string label, ref bool value, string help = null)
    {
        bool changed = ImGui.Checkbox(label, ref value);
        if (help != null) Tooltip(help);
        return changed;
    }

    static bool InvertedCheck(string label, ref bool value, string help = null)
    {
        bool inverted = !value;
        bool changed = ImGui.Checkbox(label, ref inverted);
        if (help != null) Tooltip(help);
        if (changed) value = !inverted;
        return changed;
    }

    static bool Slider(string label, ref float value, float min, float max, string format = "%.2f", string help = null)
    {
        ImGui.SetNextItemWidth(ItemWidth);
        bool changed = ImGui.SliderFloat(label, ref value, min, max, format);
        if (help != null) Tooltip(help);
        return changed;
    }

    static bool Drag(string label, ref int value, int min, int max, string help = null)
    {
        ImGui.SetNextItemWidth(ItemWidth);
        bool changed = ImGui.DragInt(label, ref value, 1f, min, max);
        if (help != null) Tooltip(help);
        return changed;
    }

    static bool Combo(string label, ref string value, string[] values, string[] labels, string help = null)
    {
        int index = Array.IndexOf(values, value);
        if (index < 0) index = 1;
        bool changed = false;
        ImGui.SetNextItemWidth(ItemWidth);
        if (ImGui.BeginCombo(label, labels[index]))
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (ImGui.Selectable(labels[i], i == index) && i != index)
                {
                    value = values[i];
                    changed = true;
                }
            }
            ImGui.EndCombo();
        }
        if (help != null) Tooltip(help);
        return changed;
    }

    static void DrawStatus(Frame frame)
    {
        if (Overlay.Error != null) Colored("The overlay stopped after an error: " + Overlay.Error, Bad);
        if (frame.UnsupportedVersion != "")
        {
            string version = frame.UnsupportedVersion;
            Colored("Game version " + version + " is not supported yet.", Bad);
            Colored("Copy MonsterHunterWilds." + version + ".map from HunterPie's Address folder", Hint);
            Colored("into reframework/data/hunter_slice/maps, then press Reload maps.", Hint);
            if (ImGui.Button("Reload maps")) Backend.RequestMapReload();
            return;
        }
        if (frame.Sequence == 0) Colored("Starting... (no data from the scan thread yet)", Hint);
        else if (frame.Status != "ok") Colored(frame.Message != "" ? frame.Message : "Status: " + frame.Status, frame.Status == "error" ? Bad : Hint);
        if (frame.Warning != "") Colored(frame.Warning, Warn);
    }

    static bool DrawPosition()
    {
        bool changed = false;
        if (ImGui.Button(Config.MoveMode ? "Lock position" : "Move overlay"))
        {
            Config.MoveMode = !Config.MoveMode;
            changed = true;
        }
        Tooltip("while unlocked the meter is always shown and can be dragged with the mouse");
        if (Config.MoveMode)
        {
            ImGui.SameLine();
            Colored("drag the meter with the mouse", Warn);
        }
        return changed;
    }

    static bool DrawVisibility()
    {
        bool changed = InvertedCheck("Also show in villages and base camps", ref Config.OnlyInHuntingZone,
            "HunterPie only shows the meter in hunting areas");
        changed |= Check("Hide while a game menu is open", ref Config.HideWhenUiOpen, "map, item box, quest board and other menus");
        changed |= Check("Show only my own row", ref Config.ShowOnlySelf);
        changed |= Check("Dim the other players", ref Config.HighlightSelf, "draws the other rows at half opacity");
        return changed;
    }

    static bool DrawContent()
    {
        bool changed = Check("DPS", ref Config.ShowDps);
        ImGui.SameLine();
        changed |= Check("Total damage", ref Config.ShowDamage);
        ImGui.SameLine();
        changed |= Check("Hunter rank (Lv.)", ref Config.ShowHr);
        ImGui.SameLine();
        changed |= Check("DPS graph", ref Config.ShowPlot);

        changed |= Check("Attack and affinity", ref Config.ShowStatus,
            "box next to the weapon icon: raw attack (white), elemental attack (yellow)\nand affinity (violet) of every player, like HunterPie");
        if (Config.ShowStatus)
        {
            ImGui.Indent(20);
            changed |= Check("Raw attack", ref Config.ShowRawAttack);
            ImGui.SameLine();
            changed |= Check("Elemental attack", ref Config.ShowElementalAttack);
            ImGui.SameLine();
            changed |= Check("Affinity", ref Config.ShowAffinity);
            ImGui.Unindent(20);
        }

        changed |= Combo("DPS counted from", ref Config.DpsStrategy, DpsStrategies, DpsStrategyLabels,
            "which time the damage is divided by, same options as HunterPie");
        if (Config.ShowPlot)
        {
            changed |= Combo("Graph shows", ref Config.PlotStrategy, PlotStrategies, PlotStrategyLabels,
                "Moving average DPS = damage of the last N seconds / N,\nso there is no spike at the start of a hunt");
            if (Config.PlotStrategy == "MovingAverageDamagePerSecond")
                changed |= Drag("Average over (s)", ref Config.PlotSamplingSeconds, 1, 60, "length of the moving average window in seconds");
            changed |= Check("Only show the last seconds of the graph", ref Config.DiscardOldPlots,
                "removes older points, the graph scrolls and the scale follows the recent values");
            if (Config.DiscardOldPlots) changed |= Drag("Visible time (s)", ref Config.PlotWindowSeconds, 5, 120);
        }
        return changed;
    }

    static bool DrawAppearance()
    {
        if (!ImGui.TreeNode("Appearance")) return false;
        bool changed = Slider("Scale", ref Config.Scale, 0.5f, 3f, "%.2fx", "1.0 = HunterPie size at 1080p");
        changed |= Slider("Text size", ref Config.TextScale, 0.8f, 1.5f, "%.2fx", "text only, on top of Scale");
        changed |= Drag("Width", ref Config.Width, 200, 1200);
        changed |= Slider("Opacity", ref Config.Opacity, 0.1f, 1f);
        changed |= Slider("Background opacity", ref Config.BackgroundOpacity, 0f, 1f);
        changed |= Drag("Position X", ref Config.X, -2000, 8000);
        changed |= Drag("Position Y", ref Config.Y, -2000, 8000);
        if (ImGui.Button("Reset appearance"))
        {
            Config.ResetAppearance();
            changed = true;
        }
        ImGui.Spacing();
        ImGui.TextUnformatted("Player colors");
        changed |= DrawColors();
        ImGui.TreePop();
        return changed;
    }

    static bool DrawColors()
    {
        bool changed = false;
        var flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuterH
            | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoHostExtendX;
        if (!ImGui.BeginTable("hunter_slice_colors", 3, flags)) return false;
        ImGui.TableSetupColumn("Player");
        ImGui.TableSetupColumn("Color");
        ImGui.TableSetupColumn("Default");
        ImGui.TableHeadersRow();
        for (int i = 0; i < Config.Colors.Length; i++)
        {
            ImGui.PushID(i);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(ColorLabels[i]);

            ImGui.TableNextColumn();
            uint argb = Config.Colors[i];
            var color = new Vector4(((argb >> 16) & 0xFF) / 255f, ((argb >> 8) & 0xFF) / 255f, (argb & 0xFF) / 255f, (argb >> 24) / 255f);
            if (ImGui.ColorEdit4("##color", ref color, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel | ImGuiColorEditFlags.AlphaBar))
            {
                static uint Byte(float v) => (uint)Math.Clamp(MathF.Round(v * 255), 0, 255);
                Config.Colors[i] = (Byte(color.W) << 24) | (Byte(color.X) << 16) | (Byte(color.Y) << 8) | Byte(color.Z);
                changed = true;
            }
            Tooltip("click to change the color of the damage bar and plot line");

            ImGui.TableNextColumn();
            if (Config.Colors[i] != Config.DefaultColors[i])
            {
                if (ImGui.Button("Reset"))
                {
                    Config.Colors[i] = Config.DefaultColors[i];
                    changed = true;
                }
            }
            else
            {
                Colored("-", Hint);
            }
            ImGui.PopID();
        }
        ImGui.EndTable();
        return changed;
    }

    static bool DrawDeveloperOptions(Frame frame)
    {
        if (!ImGui.TreeNode("Developer options"))
        {
            Backend.DebugRequested = false;
            return false;
        }
        bool changed = Slider("Scan interval (s)", ref Config.ScanInterval, 0.05f, 1f, "%.2f",
            "how often the game memory is read (on its own thread)");

        string preview = "auto (game version)";
        foreach (var (file, version) in frame.Maps)
        {
            if (file == Config.MapOverride) preview = version;
        }
        ImGui.SetNextItemWidth(ItemWidth);
        if (ImGui.BeginCombo("Address map", preview))
        {
            if (ImGui.Selectable("auto (game version)", Config.MapOverride == "") && Config.MapOverride != "")
            {
                Config.MapOverride = "";
                changed = true;
            }
            foreach (var (file, version) in frame.Maps)
            {
                if (ImGui.Selectable(version + "##" + file, file == Config.MapOverride) && file != Config.MapOverride)
                {
                    Config.MapOverride = file;
                    changed = true;
                }
            }
            ImGui.EndCombo();
        }
        Tooltip("force a map for testing; auto picks the one matching the game version");
        ImGui.SameLine();
        if (ImGui.Button("Reload maps")) Backend.RequestMapReload();

        changed |= Check("Debug logs (re2_framework_log.txt)", ref Config.DebugLogs);
        bool debugOpen = ImGui.TreeNode("Debug info");
        Backend.DebugRequested = debugOpen;
        if (debugOpen)
        {
            DrawDebug(frame);
            ImGui.TreePop();
        }
        ImGui.TreePop();
        return changed;
    }

    static void DrawDebug(Frame frame)
    {
        var info = frame.Debug;
        if (info == null)
        {
            Colored("Collecting...", Hint);
            return;
        }

        ImGui.SetNextItemOpen(true, ImGuiCond.Once);
        if (ImGui.TreeNode("Performance"))
        {
            if (BeginKeyValue("perf"))
            {
                Row("Status", string.Format(Invariant, "{0}  (frame {1})", frame.Status, frame.Sequence));
                Row("Overlay drawing", Ms(Overlay.DrawMs) + " per frame (render thread)");
                Row("Scan", string.Format(Invariant, "{0} every {1:F2} s, {2} reads (own thread)", Ms(info.ScanMs), Config.ScanInterval, info.Reads));
                foreach (var (name, ms) in info.Parts) Row("   " + name, Ms(ms), Hint);
                ImGui.EndTable();
            }
            ImGui.TreePop();
        }

        if (ImGui.TreeNode("Game"))
        {
            if (BeginKeyValue("game"))
            {
                foreach (var (key, value, level) in info.Game) Row(key, value, level == 0 ? 0 : level == 1 ? Warn : Bad);
                ImGui.EndTable();
            }
            ImGui.TreePop();
        }

        if (ImGui.TreeNode($"Party ({info.Party.Length})###party"))
        {
            Table("partytable", ["Name", "HR", "Attack", "Element", "Affinity", "Damage", "Source", "Sync", "Index / Id"], info.Party);
            ImGui.TreePop();
        }

        if (ImGui.TreeNode($"Meter ({info.Meter.Length})###meter"))
        {
            Table("metertable", ["Name", "Joined (s)", "First hit (s)", "DPS"], info.Meter);
            ImGui.TreePop();
        }

        if (ImGui.TreeNode("Overlay"))
        {
            if (BeginKeyValue("overlay"))
            {
                Row("Font", Overlay.FontStatus);
                Row("Icons", string.Format(Invariant, "{0} in atlas, {1} failed", Overlay.IconCount, Overlay.IconErrors), Overlay.IconErrors > 0 ? Warn : 0);
                ImGui.EndTable();
            }
            ImGui.TreePop();
        }

        if (info.MapReport.Length > 0 && ImGui.TreeNode("Address map"))
        {
            foreach (var line in info.MapReport) ImGui.TextUnformatted(line);
            ImGui.TreePop();
        }
    }

    const ImGuiTableFlags TableFlags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit;

    static string Ms(double ms) => ms < 0 ? "-" : ms.ToString("F3", Invariant) + " ms";

    static bool BeginKeyValue(string id)
    {
        if (!ImGui.BeginTable(id, 2, TableFlags)) return false;
        ImGui.TableSetupColumn("key", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("value", ImGuiTableColumnFlags.WidthStretch);
        return true;
    }

    static void Row(string key, string value, uint color = 0)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        Colored(key, Hint);
        ImGui.TableNextColumn();
        if (color == 0) ImGui.TextUnformatted(value);
        else Colored(value, color);
    }

    static void Table(string id, string[] headers, string[][] rows)
    {
        if (rows.Length == 0)
        {
            Colored("none", Hint);
            return;
        }
        if (!ImGui.BeginTable(id, headers.Length, TableFlags)) return;
        foreach (var header in headers) ImGui.TableSetupColumn(header);
        ImGui.TableHeadersRow();
        foreach (var row in rows)
        {
            ImGui.TableNextRow();
            foreach (var cell in row)
            {
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(cell);
            }
        }
        ImGui.EndTable();
    }
}
