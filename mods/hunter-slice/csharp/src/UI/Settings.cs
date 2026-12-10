using System;
using System.Globalization;
using System.Numerics;
using Hexa.NET.ImGui;
using static HunterSlice.Theme;
using static HunterSlice.Widgets;

namespace HunterSlice;

// the HunterSlice entry in REFramework's "Script Generated UI"
static class Settings
{
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    static readonly string[] DpsStrategies = ["RelativeToQuest", "RelativeToJoin", "RelativeToFirstHit"];
    static readonly string[] DpsStrategyLabels = ["Quest start", "Joining", "First hit"];
    static readonly string[] PlotStrategies = ["TotalDamage", "DamagePerSecond", "MovingAverageDamagePerSecond"];
    static readonly string[] PlotStrategyLabels = ["Total", "DPS", "Average"];
    static readonly string[] ColorLabels = ["You", "Player 1", "Player 2", "Player 3", "Player 4", "Support hunters (NPC)"];
    static readonly string[] ColorShortLabels = ["You", "P1", "P2", "P3", "P4", "NPC"];
    const float SwatchWidth = 38;

    // local x positions inside the panel: left edge, start of the control column, right edge
    static float s_left, s_controlX, s_right;
    static bool s_firstChip;

    public static void Draw(OverlaySnapshot frame)
    {
        if (!ImGui.TreeNode("HunterSlice"))
        {
            Scanner.DebugRequested = false;
            return;
        }
        ImGui.PushID("hunter_slice");
        Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Panel);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12));
        bool changed = false;
        if (ImGui.BeginChild("panel", Vector2.Zero, ImGuiChildFlags.AutoResizeY | ImGuiChildFlags.AlwaysUseWindowPadding,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            changed = DrawPanel(frame);
        }
        ImGui.EndChild();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
        Theme.Pop();
        ImGui.PopID();
        ImGui.TreePop();
        if (changed) Config.MarkChanged();
    }

    static bool DrawPanel(OverlaySnapshot frame)
    {
        s_left = ImGui.GetCursorPosX();
        float width = ImGui.GetContentRegionAvail().X;
        s_right = s_left + width;
        s_controlX = s_left + Math.Clamp(width * 0.42f, 140, 260);

        bool changed = DrawHeader(frame);
        if (!Config.Enabled)
        {
            Scanner.DebugRequested = false;
            return changed;
        }

        bool dim = !Config.ShowOverlay;
        if (dim)
        {
            ImGui.Spacing();
            Banner("Overlay hidden. Damage, buffs and the hunt history are still recorded.", Hint);
            ImGui.PushStyleVar(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * 0.55f);
        }
        changed |= DrawVisibility();
        changed |= DrawColumns();
        changed |= DrawDamage();
        changed |= DrawAppearance();
        if (dim) ImGui.PopStyleVar();
        changed |= DrawHistory();
        changed |= DrawAdvanced(frame);
        return changed;
    }

    static bool DrawHeader(OverlaySnapshot frame)
    {
        bool changed = false;
        WithFont(Overlay.TitleFont, 20, () => ImGui.TextUnformatted("HunterSlice"));
        var (status, color) = StatusOf(frame);
        var titleMin = ImGui.GetItemRectMin();
        float titleH = ImGui.GetItemRectSize().Y;
        WithFont(Overlay.MediumFont, 12.5f, () =>
        {
            var dl = ImGui.GetWindowDrawList();
            var size = ImGui.CalcTextSize(status) + new Vector2(30, 6);
            var pos = new Vector2(ScreenX(s_right) - size.X, titleMin.Y + (titleH - size.Y) / 2);
            dl.AddRectFilled(pos, pos + size, C(Alpha(color, 0x2A)), size.Y / 2);
            dl.AddCircleFilled(pos + new Vector2(12, size.Y / 2), 3.5f, C(color));
            dl.AddText(pos + new Vector2(21, 3), C(color), status);
            if (ImGui.IsMouseHoveringRect(pos, pos + size) && !string.IsNullOrEmpty(frame.Message) && ImGui.IsWindowHovered())
                ImGui.SetTooltip(frame.Message);
        });

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Enabled");
        Tooltip("turns HunterSlice off completely: no overlay and no recording");
        ImGui.SameLine(0, 10);
        changed |= Switch("##enabled", ref Config.Enabled);
        if (Config.Enabled)
        {
            ImGui.SameLine(0, 28);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Overlay");
            Tooltip("hides only the meter; damage, buffs and the hunt history are still recorded");
            ImGui.SameLine(0, 10);
            changed |= Switch("##overlay", ref Config.ShowOverlay);
        }

        int count = HistoryStore.Records.Length;
        if (Button("##history", HistoryWindow.Open ? "Close hunt history" : "Hunt history (" + count.ToString(Invariant) + ")", true))
            HistoryWindow.Open = !HistoryWindow.Open;
        Tooltip("your finished quests with damage, carts, hunters, buffs and a damage graph");
        if (Config.Enabled)
        {
            ImGui.SameLine(0, 8);
            if (Button("##move", Config.MoveMode ? "Lock position" : "Move overlay"))
            {
                Config.MoveMode = !Config.MoveMode;
                changed = true;
            }
            Tooltip("while unlocked the meter is always shown and can be dragged with the mouse");
            if (Config.MoveMode) Banner("Drag the meter with the mouse, then press Lock position.", Yellow);
        }
        DrawStatus(frame);
        return changed;
    }

    static (string Text, uint Color) StatusOf(OverlaySnapshot frame)
    {
        if (Overlay.Error != null) return ("Error", Red);
        if (!Config.Enabled) return ("Off", Gray);
        if (frame.UnsupportedVersion != "") return ("Unsupported", Red);
        if (frame.Sequence == 0) return ("Starting", Gray);
        return frame.Status switch
        {
            "ok" => ("Tracking", Green),
            "error" => ("Error", Red),
            "unsupported" => ("Unsupported", Red),
            "disabled" => ("Off", Gray),
            _ => ("Waiting", Yellow),
        };
    }

    static void DrawStatus(OverlaySnapshot frame)
    {
        if (Overlay.Error != null) Banner("The overlay stopped after an error: " + Overlay.Error, Red);
        if (!Config.Enabled || frame.Sequence == 0) return;
        if (frame.UnsupportedVersion != "")
        {
            string version = frame.UnsupportedVersion;
            Banner("Game version " + version + " is not supported yet. Copy MonsterHunterWilds." + version
                + ".map from HunterPie's Address folder into reframework/data/hunter_slice/maps, then press Reload maps.", Red);
            if (Button("##reload_unsupported", "Reload maps")) Scanner.RequestMapReload();
            return;
        }
        if (frame.Status is not "ok" and not "disabled" && !string.IsNullOrEmpty(frame.Message))
            Banner(frame.Message, frame.Status == "error" ? Red : Yellow);
        if (frame.Warning != "") Banner(frame.Warning, Yellow);
    }

    static bool DrawVisibility()
    {
        Section("Visibility");
        bool everywhere = !Config.OnlyInHuntingZone;
        bool changed = SwitchRow("Show in villages and base camps", ref everywhere, "HunterPie only shows the meter in hunting areas");
        if (changed) Config.OnlyInHuntingZone = !everywhere;
        changed |= SwitchRow("Hide while a game menu is open", ref Config.HideWhenUiOpen, "map, item box, quest board and other menus");
        changed |= SwitchRow("Only my own row", ref Config.ShowOnlySelf);
        changed |= SwitchRow("Dim the other players", ref Config.HighlightSelf, "draws the other rows at half opacity");
        return changed;
    }

    static bool DrawColumns()
    {
        Section("Columns");
        s_firstChip = true;
        bool changed = ChipToggle("DPS", ref Config.ShowDps, "damage per second");
        changed |= ChipToggle("Total damage", ref Config.ShowDamage, "damage dealt so far");
        changed |= ChipToggle("HR", ref Config.ShowHr, "hunter rank (Lv.) next to the name");
        changed |= ChipToggle("Graph", ref Config.ShowPlot, "DPS graph under the rows");

        const string statusHelp = "box next to the weapon icon, like HunterPie";
        bool raw = Config.ShowStatus && Config.ShowRawAttack;
        bool element = Config.ShowStatus && Config.ShowElementalAttack;
        bool affinity = Config.ShowStatus && Config.ShowAffinity;
        if (ChipToggle("Raw", ref raw, "raw attack (white), " + statusHelp)) changed |= SetStatus(0, raw);
        if (ChipToggle("Element", ref element, "elemental attack (yellow), " + statusHelp)) changed |= SetStatus(1, element);
        if (ChipToggle("Affinity", ref affinity, "affinity (violet), " + statusHelp)) changed |= SetStatus(2, affinity);
        return changed;
    }

    // the status box is shown as soon as one of its three values is on
    static bool SetStatus(int which, bool on)
    {
        if (on && !Config.ShowStatus)
        {
            Config.ShowStatus = true;
            Config.ShowRawAttack = Config.ShowElementalAttack = Config.ShowAffinity = false;
        }
        if (which == 0) Config.ShowRawAttack = on;
        else if (which == 1) Config.ShowElementalAttack = on;
        else Config.ShowAffinity = on;
        Config.ShowStatus = Config.ShowRawAttack || Config.ShowElementalAttack || Config.ShowAffinity;
        return true;
    }

    static bool DrawDamage()
    {
        Section("Damage");
        bool changed = SegmentedRow("DPS counted from", ref Config.DpsStrategy, DpsStrategies, DpsStrategyLabels,
            "which time the damage is divided by, same options as HunterPie (default: Joining)");
        ImGui.BeginDisabled(!Config.ShowPlot);
        changed |= SegmentedRow("Graph shows", ref Config.PlotStrategy, PlotStrategies, PlotStrategyLabels,
            "Average = damage of the last N seconds / N,\nso there is no spike at the start of a hunt");
        ImGui.BeginDisabled(Config.PlotStrategy != "MovingAverageDamagePerSecond");
        changed |= IntSliderRow("Average over", ref Config.PlotSamplingSeconds, 1, 60, "%d s", Config.DefaultPlotSeconds,
            "length of the moving average window");
        ImGui.EndDisabled();

        Label("Scrolling graph", "removes older points, the graph scrolls and the scale follows the recent values", 160);
        changed |= Switch("##scrolling", ref Config.DiscardOldPlots);
        ImGui.SameLine(0, 10);
        ImGui.BeginDisabled(!Config.DiscardOldPlots);
        ImGui.SetNextItemWidth(s_right - ImGui.GetCursorPosX() - ResetWidth - 6);
        changed |= ImGui.SliderInt("##visible", ref Config.PlotWindowSeconds, 5, 120, "last %d s");
        ImGui.SameLine(0, 6);
        if (ResetIcon("##reset_visible", Config.PlotWindowSeconds != Config.DefaultPlotSeconds))
        {
            Config.PlotWindowSeconds = Config.DefaultPlotSeconds;
            changed = true;
        }
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        return changed;
    }

    static bool DrawAppearance()
    {
        Section("Appearance");
        bool changed = SliderRow("Scale", ref Config.Scale, 0.5f, 3f, "%.2fx", Config.DefaultScale, "1.0 = HunterPie size at 1080p");
        changed |= SliderRow("Text size", ref Config.TextScale, 0.8f, 1.5f, "%.2fx", Config.DefaultTextScale, "text only, on top of Scale");
        changed |= IntSliderRow("Width", ref Config.Width, 200, 1200, "%d px", Config.DefaultWidth);
        changed |= PercentRow("Opacity", ref Config.Opacity, 0.1f, Config.DefaultOpacity);
        changed |= PercentRow("Background", ref Config.BackgroundOpacity, 0f, Config.DefaultBackgroundOpacity);

        Label("Position", "top left corner of the meter in pixels, or use Move overlay to drag it", 160);
        float w = (s_right - ImGui.GetCursorPosX() - ResetWidth - 14) / 2;
        ImGui.SetNextItemWidth(w);
        changed |= ImGui.DragInt("##x", ref Config.X, 1, -2000, 8000, "X  %d");
        ImGui.SameLine(0, 8);
        ImGui.SetNextItemWidth(w);
        changed |= ImGui.DragInt("##y", ref Config.Y, 1, -2000, 8000, "Y  %d");
        ImGui.SameLine(0, 6);
        if (ResetIcon("##reset_position", Config.X != Config.DefaultX || Config.Y != Config.DefaultY))
        {
            Config.X = Config.DefaultX;
            Config.Y = Config.DefaultY;
            changed = true;
        }

        changed |= DrawColors();
        return changed;
    }

    static bool DrawColors()
    {
        Label("Player colors", "click to change the color of the damage bar and graph line, right-click to reset", SwatchWidth * ColorLabels.Length);
        bool changed = false;
        var dl = ImGui.GetWindowDrawList();
        for (int i = 0; i < Config.Colors.Length; i++)
        {
            if (i > 0) ImGui.SameLine(0, 0);
            ImGui.PushID(i);
            var pos = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton("##swatch", new Vector2(SwatchWidth, ImGui.GetFrameHeight() + 14))) ImGui.OpenPopup("picker");
            bool isDefault = Config.Colors[i] == Config.DefaultColors[i];
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right) && !isDefault)
            {
                Config.Colors[i] = Config.DefaultColors[i];
                changed = true;
            }
            Tooltip(ColorLabels[i] + (isDefault ? "" : "\nright-click to reset"));
            float hover = Fade(ImGui.GetItemID(), ImGui.IsItemHovered());
            var center = pos + new Vector2(SwatchWidth / 2, 12);
            dl.AddCircleFilled(center, 9 + hover * 1.5f, C(Overlay.ToImGui(Config.Colors[i] | 0xFF000000)));
            if (hover > 0.01f) dl.AddCircle(center, 12 + hover, C(Alpha(TextColor, (uint)(0x90 * hover))), 0, 1.5f);
            var label = Measure(Overlay.BodyFont, 12, ColorShortLabels[i]);
            Theme.Draw(dl, Overlay.BodyFont, 12, new Vector2(center.X - label.X / 2, pos.Y + 25), isDefault ? Hint : TextColor, ColorShortLabels[i]);

            if (ImGui.BeginPopup("picker"))
            {
                uint argb = Config.Colors[i];
                var color = new Vector4(((argb >> 16) & 0xFF) / 255f, ((argb >> 8) & 0xFF) / 255f, (argb & 0xFF) / 255f, (argb >> 24) / 255f);
                ImGui.TextUnformatted(ColorLabels[i]);
                if (ImGui.ColorPicker4("##pick", ref color, ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.NoSidePreview))
                {
                    static uint Byte(float v) => (uint)Math.Clamp(MathF.Round(v * 255), 0, 255);
                    Config.Colors[i] = (Byte(color.W) << 24) | (Byte(color.X) << 16) | (Byte(color.Y) << 8) | Byte(color.Z);
                    changed = true;
                }
                ImGui.BeginDisabled(Config.Colors[i] == Config.DefaultColors[i]);
                if (Button("##reset_color", "Reset to default"))
                {
                    Config.Colors[i] = Config.DefaultColors[i];
                    changed = true;
                }
                ImGui.EndDisabled();
                ImGui.EndPopup();
            }
            ImGui.PopID();
        }
        return changed;
    }

    static bool DrawHistory()
    {
        Section("Hunt history");
        return SwitchRow("Record damage breakdown and buffs", ref Config.TrackCombat,
            "hooks the game's hit marker for your hits (" + HitTracker.State + ")",
            "Your hits, damage types and buff uptimes, shown in the hunt history.");
    }

    static bool DrawAdvanced(OverlaySnapshot frame)
    {
        ImGui.Dummy(new Vector2(0, 2));
        if (!ImGui.TreeNode("Advanced"))
        {
            Scanner.DebugRequested = false;
            return false;
        }
        bool changed = SliderRow("Scan interval", ref Config.ScanInterval, 0.05f, 1f, "%.2f s", Config.DefaultScanInterval,
            "how often the game memory is read (on its own thread)");

        string preview = "auto (game version)";
        foreach (var (file, version) in frame.Maps)
        {
            if (file == Config.MapOverride) preview = version;
        }
        Label("Address map", "force a map for testing; auto picks the one matching the game version", 220);
        ImGui.SetNextItemWidth(s_right - ImGui.GetCursorPosX() - ButtonWidth("Reload maps") - 8);
        if (ImGui.BeginCombo("##map", preview))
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
        ImGui.SameLine(0, 8);
        if (Button("##reload", "Reload maps")) Scanner.RequestMapReload();

        changed |= SwitchRow("Debug logs", ref Config.DebugLogs, "writes extra lines to re2_framework_log.txt");
        bool debugOpen = ImGui.TreeNode("Debug info");
        Scanner.DebugRequested = debugOpen;
        if (debugOpen)
        {
            DrawDebug(frame);
            ImGui.TreePop();
        }
        ImGui.TreePop();
        return changed;
    }

    static float ScreenX(float local) => ImGui.GetWindowPos().X + local - ImGui.GetScrollX();

    // label on the left, then the cursor moves to the control column, or below the label when the control does not fit
    static void Label(string text, string help = null, float controlWidth = 0, bool rightAligned = false)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(text);
        if (help != null) Tooltip(help);
        float end = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetScrollX();
        float x = rightAligned ? s_right - controlWidth : s_controlX;
        if (end + 12 <= x && x + controlWidth <= s_right + 0.5f) ImGui.SameLine(x);
        else ImGui.SetCursorPosX(rightAligned ? x : s_left + 16);
    }

    static float SwitchWidth => (ImGui.GetFrameHeight() - 8) * 1.8f;

    static bool SwitchRow(string label, ref bool value, string help = null, string note = null)
    {
        Label(label, help, SwitchWidth, true);
        bool changed = Switch("##" + label, ref value);
        if (note != null)
        {
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() - 6);
            WithFont(Overlay.BodyFont, 13, () =>
            {
                ImGui.PushTextWrapPos(s_right - SwitchWidth - 12);
                ImGui.PushStyleColor(ImGuiCol.Text, Hint);
                ImGui.TextUnformatted(note);
                ImGui.PopStyleColor();
                ImGui.PopTextWrapPos();
            });
        }
        return changed;
    }

    static bool ChipToggle(string label, ref bool value, string help)
    {
        if (!s_firstChip)
        {
            ImGui.SameLine(0, 6);
            if (ImGui.GetCursorPosX() + ChipWidth(label) > s_right) ImGui.NewLine();
        }
        s_firstChip = false;
        bool clicked = Chip("##chip_" + label, label, value);
        Tooltip(help);
        if (clicked) value = !value;
        return clicked;
    }

    static bool SegmentedRow(string label, ref string value, string[] values, string[] labels, string help)
    {
        int index = Array.IndexOf(values, value);
        if (index < 0) index = 1;
        Label(label, help, SegmentedWidth(labels));
        int next = Segmented("##" + label, labels, index);
        if (next == index) return false;
        value = values[next];
        return true;
    }

    static bool SliderRow(string label, ref float value, float min, float max, string format, float fallback, string help = null)
    {
        Label(label, help, 160);
        ImGui.SetNextItemWidth(s_right - ImGui.GetCursorPosX() - ResetWidth - 6);
        bool changed = ImGui.SliderFloat("##" + label, ref value, min, max, format);
        ImGui.SameLine(0, 6);
        if (ResetIcon("##reset_" + label, MathF.Abs(value - fallback) > 0.001f))
        {
            value = fallback;
            changed = true;
        }
        return changed;
    }

    static bool PercentRow(string label, ref float value, float min, float fallback)
    {
        float percent = value * 100;
        if (!SliderRow(label, ref percent, min * 100, 100, "%.0f%%", fallback * 100)) return false;
        value = percent / 100;
        return true;
    }

    static bool IntSliderRow(string label, ref int value, int min, int max, string format, int fallback, string help = null)
    {
        Label(label, help, 160);
        ImGui.SetNextItemWidth(s_right - ImGui.GetCursorPosX() - ResetWidth - 6);
        bool changed = ImGui.SliderInt("##" + label, ref value, min, max, format);
        ImGui.SameLine(0, 6);
        if (ResetIcon("##reset_" + label, value != fallback))
        {
            value = fallback;
            changed = true;
        }
        return changed;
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

    static void DrawDebug(OverlaySnapshot frame)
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
                Row("Hit hook", HitTracker.Timing);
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
                foreach (var (key, value, level) in info.Game) Row(key, value, level == 0 ? 0 : level == 1 ? Yellow : Red);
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
                Row("Icons", string.Format(Invariant, "{0} in atlas, {1} failed", Overlay.IconCount, Overlay.IconErrors), Overlay.IconErrors > 0 ? Yellow : 0);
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
