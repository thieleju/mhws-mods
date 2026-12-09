using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Hexa.NET.ImGui;

namespace HunterSlice;

// window with the finished hunts, opened from the settings, shown while the REFramework menu is open
static class HistoryWindow
{
    const uint Hint = 0xFFB4B4B4, Green = 0xFF65CA1A, Red = 0xFF6211F4, Yellow = 0xFF22A5F6, Gray = 0xFF959492;
    const float ListWidth = 300, RowHeight = 26;
    static readonly int[] DpsWindows = [10, 30, 60];
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    static readonly Stopwatch s_clock = Stopwatch.StartNew();

    public static bool Open;
    static HuntRecord s_selected;
    static bool s_showDps = true;
    static int s_dpsWindow = 30;
    static double s_deleteArmedUntil;
    static HuntRecord[] s_summaryOf;
    static int s_cleared;
    static double s_huntingTime;

    public static void Render()
    {
        if (!Open || !Host.IsDrawingUI) return;
        var records = History.Records;
        if (s_selected == null || Array.IndexOf(records, s_selected) < 0) s_selected = records.Length > 0 ? records[^1] : null;

        ImGui.SetNextWindowSize(new Vector2(980, 640), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(720, 420), new Vector2(float.MaxValue, float.MaxValue));
        bool open = true;
        if (ImGui.Begin("Hunter Slice - Hunt history###hunter_slice_history", ref open, ImGuiWindowFlags.NoCollapse))
        {
            DrawList(records);
            ImGui.SameLine();
            DrawDetail(s_selected);
        }
        ImGui.End();
        if (!open) Open = false;
    }

    static void DrawList(HuntRecord[] records)
    {
        ImGui.BeginChild("list", new Vector2(ListWidth, 0), ImGuiChildFlags.Borders);
        if (records != s_summaryOf)
        {
            s_summaryOf = records;
            s_cleared = 0;
            s_huntingTime = 0;
            foreach (var r in records)
            {
                if (r.Status == "Success") s_cleared++;
                s_huntingTime += r.Duration;
            }
        }
        Title(records.Length == 1 ? "1 hunt" : records.Length.ToString(Invariant) + " hunts", 17);
        Colored(string.Format(Invariant, "{0} cleared  ·  {1} hunting", s_cleared, Duration(s_huntingTime)), Hint);
        ImGui.Separator();

        if (!History.Loaded)
        {
            Colored("Loading...", Hint);
        }
        else if (records.Length == 0)
        {
            ImGui.PushTextWrapPos(0);
            Colored("No hunts yet. Every finished quest is saved here automatically.", Hint);
            ImGui.PopTextWrapPos();
        }

        ImGui.BeginChild("rows", Vector2.Zero);
        var dl = ImGui.GetWindowDrawList();
        float line = ImGui.GetTextLineHeight();
        float h = line * 2 + 12;
        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(records.Length, h + ImGui.GetStyle().ItemSpacing.Y);
        while (clipper.Step())
        {
            for (int row = clipper.DisplayStart; row < clipper.DisplayEnd; row++)
            {
                int i = records.Length - 1 - row;
                var r = records[i];
                ImGui.PushID(i);
                var pos = ImGui.GetCursorScreenPos();
                if (ImGui.Selectable("##hunt", r == s_selected, ImGuiSelectableFlags.None, new Vector2(0, h))) s_selected = r;
                float w = ImGui.GetItemRectSize().X;
                dl.AddRectFilled(pos + new Vector2(0, 4), pos + new Vector2(3, h - 4), StatusColor(r.Status), 1.5f);

                dl.AddText(pos + new Vector2(10, 5), ImGui.GetColorU32(ImGuiCol.Text), Fit(QuestTitle(r), w - 16));

                string status = StatusLabel(r.Status);
                float y = pos.Y + 7 + line;
                string date = r.EndedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Invariant);
                dl.AddText(new Vector2(pos.X + w - ImGui.CalcTextSize(date).X - 6, y), Hint, date);
                dl.AddText(new Vector2(pos.X + 10, y), StatusColor(r.Status), status);
                string details = string.Format(Invariant, "  ·  {0}  ·  {1}", Duration(r.Duration), Hunters(r));
                dl.AddText(new Vector2(pos.X + 10 + ImGui.CalcTextSize(status).X, y), Hint, details);
                ImGui.PopID();
            }
        }
        clipper.End();
        clipper.Destroy();
        ImGui.EndChild();
        ImGui.EndChild();
    }

    static void DrawDetail(HuntRecord r)
    {
        ImGui.BeginChild("detail", Vector2.Zero);
        if (r == null)
        {
            Colored("Finish a quest to see its statistics here.", Hint);
            ImGui.EndChild();
            return;
        }

        Title(QuestTitle(r), 24);
        Colored(r.EndedAt.ToLocalTime().ToString("dddd, yyyy-MM-dd  HH:mm", Invariant), Hint);
        ImGui.Spacing();

        long total = r.TotalDamage;
        double teamDps = r.Duration > 0 ? total / r.Duration : 0;
        Cards([
            ("Duration", Duration(r.Duration), 0),
            ("Carts", r.MaxDeaths > 0 ? r.Deaths.ToString(Invariant) + " / " + r.MaxDeaths.ToString(Invariant) : r.Deaths.ToString(Invariant),
                r.Deaths > 0 ? (r.MaxDeaths > 0 && r.Deaths >= r.MaxDeaths ? Red : Yellow) : 0),
            ("Hunters", Hunters(r), 0),
            ("Total damage", Number(total), 0),
            ("Team DPS", teamDps.ToString("F1", Invariant), 0),
        ]);
        ImGui.Spacing();
        ImGui.Spacing();

        var order = new int[r.Players.Length];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) => r.Players[b].Damage.CompareTo(r.Players[a].Damage));
        var players = Array.ConvertAll(order, i => r.Players[i]);
        DrawPlayers(players, total);
        ImGui.Spacing();
        ImGui.Spacing();

        float footer = ImGui.GetFrameHeightWithSpacing();
        var timelines = History.Timelines(r);
        var sorted = timelines == null ? null : Array.ConvertAll(order, i => i < timelines.Length ? timelines[i] : []);
        DrawChart(players, sorted, r.Duration, ImGui.GetContentRegionAvail().Y - footer);
        DrawDelete(r);
        ImGui.EndChild();
    }

    static void Cards((string Label, string Value, uint Color)[] cards)
    {
        const float gap = 8, height = 54;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        float width = ImGui.GetContentRegionAvail().X;
        float cardW = (width - gap * (cards.Length - 1)) / cards.Length;
        uint background = ImGui.GetColorU32(ImGuiCol.FrameBg);
        for (int i = 0; i < cards.Length; i++)
        {
            var min = pos + new Vector2(i * (cardW + gap), 0);
            dl.AddRectFilled(min, min + new Vector2(cardW, height), background, 6);
            dl.AddText(min + new Vector2(10, 7), Hint, cards[i].Label);
            uint color = cards[i].Color != 0 ? cards[i].Color : ImGui.GetColorU32(ImGuiCol.Text);
            var font = Overlay.TitleFont;
            if (!font.IsNull) ImGui.PushFont(font, 19);
            dl.AddText(min + new Vector2(10, font.IsNull ? 27 : 24), color, cards[i].Value);
            if (!font.IsNull) ImGui.PopFont();
        }
        ImGui.Dummy(new Vector2(width, height));
    }

    static void DrawPlayers(HuntPlayer[] players, long total)
    {
        var flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX;
        if (!ImGui.BeginTable("players", 9, flags)) return;
        ImGui.TableSetupColumn("##weapon", ImGuiTableColumnFlags.WidthFixed, RowHeight);
        ImGui.TableSetupColumn("Hunter", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("HR", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Damage", ImGuiTableColumnFlags.WidthStretch, 1.6f);
        ImGui.TableSetupColumn("Share", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("DPS", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Attack", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Element", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Affinity", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableHeadersRow();

        int top = players.Length > 0 ? Math.Max(1, players[0].Damage) : 1;
        var dl = ImGui.GetWindowDrawList();
        foreach (var p in players)
        {
            uint color = PlayerColor(p);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, RowHeight);

            ImGui.TableNextColumn();
            var pos = ImGui.GetCursorScreenPos();
            dl.AddRectFilled(pos + new Vector2(0, 3), pos + new Vector2(3, RowHeight - 3), color, 1.5f);
            Overlay.WeaponIcon(dl, p.Weapon, pos.X + 5, pos.Y + 2, RowHeight - 4);

            ImGui.TableNextColumn();
            Cell(p.Name);
            if (p.IsUser || p.IsNpc)
            {
                ImGui.SameLine();
                Cell(p.IsUser ? "(you)" : "(support)", Hint);
            }
            if (Presence(p) is string presence)
            {
                ImGui.SameLine();
                Cell(presence, Hint);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("time in the quest");
            }

            ImGui.TableNextColumn();
            Cell(p.IsNpc ? "-" : p.HunterRank.ToString(Invariant), p.IsNpc ? Hint : 0);

            ImGui.TableNextColumn();
            pos = ImGui.GetCursorScreenPos();
            float width = ImGui.GetContentRegionAvail().X;
            float bar = width * Math.Max(0, p.Damage) / top;
            dl.AddRectFilled(pos + new Vector2(0, 4), pos + new Vector2(bar, RowHeight - 4), (color & 0x00FFFFFF) | 0x66000000, 3);
            ImGui.SetCursorScreenPos(pos + new Vector2(6, 0));
            Cell(Number(p.Damage));

            ImGui.TableNextColumn();
            Cell((total > 0 ? p.Damage * 100.0 / total : 0).ToString("F1", Invariant) + " %");
            ImGui.TableNextColumn();
            Cell(p.Dps.ToString("F1", Invariant));
            ImGui.TableNextColumn();
            Cell(p.IsNpc || p.Attack == null ? "-" : p.Attack.Value.ToString("F0", Invariant), p.IsNpc ? Hint : 0);
            ImGui.TableNextColumn();
            Cell(p.IsNpc || p.Element == null ? "-" : p.Element.Value.ToString("F0", Invariant), p.IsNpc ? Hint : 0);
            ImGui.TableNextColumn();
            Cell(p.IsNpc || p.Affinity == null ? "-" : p.Affinity.Value.ToString("F0", Invariant) + " %", p.IsNpc ? Hint : 0);
        }
        ImGui.EndTable();
    }

    static void DrawChart(HuntPlayer[] players, float[][] timelines, double duration, float height)
    {
        Title("Damage over time", 15);
        var style = ImGui.GetStyle();
        float comboWidth = ImGui.CalcTextSize("60 s").X + ImGui.GetFrameHeight() + style.FramePadding.X * 2;
        float controls = RadioWidth("DPS") + RadioWidth("Total damage") + comboWidth + style.ItemSpacing.X * 2;
        ImGui.SameLine(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - controls);
        if (ImGui.RadioButton("DPS", s_showDps)) s_showDps = true;
        ImGui.SameLine();
        ImGui.BeginDisabled(!s_showDps);
        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.BeginCombo("##dps_window", s_dpsWindow.ToString(Invariant) + " s"))
        {
            foreach (int seconds in DpsWindows)
                if (ImGui.Selectable(seconds.ToString(Invariant) + " s", seconds == s_dpsWindow)) s_dpsWindow = seconds;
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("DPS averaged over this time span");
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.RadioButton("Total damage", !s_showDps)) s_showDps = false;

        height -= ImGui.GetFrameHeightWithSpacing();
        if (height < 80) return;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        float width = ImGui.GetContentRegionAvail().X;
        dl.AddRectFilled(pos, pos + new Vector2(width, height), ImGui.GetColorU32(ImGuiCol.FrameBg), 6);
        ImGui.Dummy(new Vector2(width, height));
        bool hovered = ImGui.IsItemHovered();
        if (timelines == null || timelines.Length == 0)
        {
            string text = timelines == null ? "Loading graph..." : "No graph data for this hunt";
            dl.AddText(pos + (new Vector2(width, height) - ImGui.CalcTextSize(text)) / 2, Hint, text);
            return;
        }

        var series = new (float[] X, float[] Y, int[] Segment, uint Color)[players.Length];
        double maxY = 1;
        for (int i = 0; i < players.Length; i++)
        {
            series[i] = Series(players[i], timelines[i]);
            foreach (float y in series[i].Y) maxY = Math.Max(maxY, y);
        }
        double maxX = Math.Max(1, duration);
        foreach (var s in series)
        {
            if (s.X.Length > 0) maxX = Math.Max(maxX, s.X[^1]);
        }

        double stepY = NiceStep(maxY, 4);
        maxY = Math.Ceiling(maxY / stepY) * stepY;
        float labelW = ImGui.CalcTextSize(Number(maxY)).X;
        float line = ImGui.GetTextLineHeight();
        var min = pos + new Vector2(labelW + 18, 10);
        var max = pos + new Vector2(width - 14, height - line - 10);
        float plotW = max.X - min.X, plotH = max.Y - min.Y;
        if (plotW < 20 || plotH < 20) return;
        float X(double t) => min.X + (float)(t / maxX) * plotW;
        float Y(double v) => max.Y - (float)(v / maxY) * plotH;

        uint grid = ImGui.GetColorU32(ImGuiCol.Border);
        for (double v = 0; v <= maxY + stepY / 2; v += stepY)
        {
            float y = Y(v);
            dl.AddLine(new Vector2(min.X, y), new Vector2(max.X, y), grid);
            string label = Number(v);
            dl.AddText(new Vector2(min.X - 8 - ImGui.CalcTextSize(label).X, y - line / 2), Hint, label);
        }
        double stepX = NiceTimeStep(maxX);
        for (double t = 0; t <= maxX + 0.01; t += stepX)
        {
            string label = Duration(t);
            float w = ImGui.CalcTextSize(label).X;
            dl.AddText(new Vector2(Math.Clamp(X(t) - w / 2, min.X - w / 2, max.X - w), max.Y + 4), Hint, label);
        }

        dl.PushClipRect(min - new Vector2(2, 2), max + new Vector2(2, 2), true);
        for (int i = series.Length - 1; i >= 0; i--)
        {
            var s = series[i];
            for (int k = 1; k < s.X.Length; k++)
            {
                if (s.Segment[k] != s.Segment[k - 1]) continue; // not in the quest in between
                dl.AddLine(new Vector2(X(s.X[k - 1]), Y(s.Y[k - 1])), new Vector2(X(s.X[k]), Y(s.Y[k])), s.Color, 2);
            }
        }
        dl.PopClipRect();

        // joins and leaves: a line in the hunter's color with a filled (joined) or hollow (left) dot on top
        var events = new List<(double Time, int Player, bool Join)>();
        for (int i = 0; i < players.Length; i++)
        {
            var stints = players[i].Stints;
            if (stints == null) continue;
            for (int k = 0; k + 1 < stints.Length; k += 2)
            {
                if (stints[k] > History.JoinGraceSeconds) events.Add((stints[k], i, true));
                if (stints[k + 1] >= 0) events.Add((stints[k + 1], i, false));
            }
        }
        foreach (var e in events)
        {
            float x = X(e.Time);
            uint color = series[e.Player].Color;
            dl.AddLine(new Vector2(x, min.Y + 4), new Vector2(x, max.Y), (color & 0x00FFFFFF) | 0x90000000, 1.5f);
            if (e.Join) dl.AddCircleFilled(new Vector2(x, min.Y + 4), 4, color);
            else
            {
                dl.AddCircleFilled(new Vector2(x, min.Y + 4), 4, ImGui.GetColorU32(ImGuiCol.FrameBg));
                dl.AddCircle(new Vector2(x, min.Y + 4), 4, color, 0, 1.5f);
            }
        }

        var mouse = ImGui.GetMousePos();
        if (!hovered || mouse.X < min.X || mouse.X > max.X) return;
        double time = (mouse.X - min.X) / plotW * maxX;
        dl.AddLine(new Vector2(mouse.X, min.Y), new Vector2(mouse.X, max.Y), Hint);
        ImGui.BeginTooltip();
        ImGui.TextUnformatted(Duration(time));
        double tolerance = 6 / plotW * maxX;
        foreach (var e in events)
        {
            if (Math.Abs(e.Time - time) <= tolerance)
                Colored(players[e.Player].Name + (e.Join ? " joined at " : " left at ") + Duration(e.Time), series[e.Player].Color);
        }
        for (int i = 0; i < players.Length; i++)
        {
            if (!Present(players[i], time)) continue;
            int k = Nearest(series[i].X, time);
            if (k < 0) continue;
            dl.AddCircleFilled(new Vector2(X(series[i].X[k]), Y(series[i].Y[k])), 4, series[i].Color);
            Colored(players[i].Name + ":  " + Number(series[i].Y[k]) + (s_showDps ? " /s" : ""), series[i].Color);
        }
        ImGui.EndTooltip();
    }

    static (float[] X, float[] Y, int[] Segment, uint Color) Series(HuntPlayer p, float[] timeline)
    {
        int count = timeline.Length / 2;
        var xs = new float[count];
        var ys = new float[count];
        var segment = new int[count];
        for (int i = 0; i < count; i++)
        {
            xs[i] = timeline[i * 2];
            ys[i] = timeline[i * 2 + 1];
            segment[i] = i > 0 && LeftBetween(p, xs[i - 1], xs[i]) ? segment[i - 1] + 1 : i > 0 ? segment[i - 1] : 0;
        }
        if (s_showDps)
        {
            var dps = new float[count];
            int j = 0;
            for (int i = 0; i < count; i++)
            {
                // keep at least the previous point, samples can be further apart than short windows
                while (j < i && segment[j] != segment[i]) j++;
                while (j < i - 1 && xs[i] - xs[j] > s_dpsWindow) j++;
                float span = xs[i] - xs[j];
                dps[i] = span > 0 ? (ys[i] - ys[j]) / span : 0;
            }
            ys = dps;
        }
        return (xs, ys, segment, PlayerColor(p));
    }

    // the hunter left the quest between these two samples
    static bool LeftBetween(HuntPlayer p, float a, float b)
    {
        var stints = p.Stints;
        if (stints == null) return false;
        for (int k = 1; k < stints.Length; k += 2)
        {
            if (stints[k] >= a && stints[k] < b) return true;
        }
        return false;
    }

    static bool Present(HuntPlayer p, double time)
    {
        var stints = p.Stints;
        if (stints == null) return true;
        for (int k = 0; k + 1 < stints.Length; k += 2)
        {
            double join = stints[k] <= History.JoinGraceSeconds ? 0 : stints[k];
            if (time >= join - 1 && (stints[k + 1] < 0 || time <= stints[k + 1] + 1)) return true;
        }
        return false;
    }

    // "joined 2:31", "left 5:10", "2:31 - 5:10", several stints separated by commas
    static string Presence(HuntPlayer p)
    {
        var stints = p.Stints;
        if (stints == null) return null;
        var parts = new List<string>();
        for (int k = 0; k + 1 < stints.Length; k += 2)
        {
            bool fromStart = stints[k] <= History.JoinGraceSeconds, toEnd = stints[k + 1] < 0;
            parts.Add(fromStart && toEnd ? "whole quest"
                : fromStart ? "left " + Duration(stints[k + 1])
                : toEnd ? "joined " + Duration(stints[k])
                : Duration(stints[k]) + " - " + Duration(stints[k + 1]));
        }
        return string.Join(", ", parts);
    }

    static int Nearest(float[] xs, double time)
    {
        int best = -1;
        double distance = double.MaxValue;
        for (int i = 0; i < xs.Length; i++)
        {
            double d = Math.Abs(xs[i] - time);
            if (d < distance)
            {
                distance = d;
                best = i;
            }
        }
        return best;
    }

    static void DrawDelete(HuntRecord r)
    {
        double now = s_clock.Elapsed.TotalSeconds;
        bool armed = now < s_deleteArmedUntil;
        string label = armed ? "Click again to delete" : "Delete hunt";
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(label).X - ImGui.GetStyle().FramePadding.X * 2);
        if (armed) ImGui.PushStyleColor(ImGuiCol.Button, 0xFF3030B0);
        bool clicked = ImGui.Button(label);
        if (armed) ImGui.PopStyleColor();
        if (!clicked) return;
        if (armed)
        {
            History.Delete(r);
            s_selected = null;
            s_deleteArmedUntil = 0;
        }
        else
        {
            s_deleteArmedUntil = now + 3;
        }
    }

    static void Title(string text, float size)
    {
        var font = Overlay.TitleFont;
        if (font.IsNull)
        {
            ImGui.TextUnformatted(text);
            return;
        }
        ImGui.PushFont(font, size);
        ImGui.TextUnformatted(text);
        ImGui.PopFont();
    }

    static string Fit(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width) return text;
        int length = text.Length;
        while (length > 1 && ImGui.CalcTextSize(text[..length] + "...").X > width) length--;
        return text[..length].TrimEnd() + "...";
    }

    static float RadioWidth(string label) =>
        ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(label).X;

    static void Cell(string text, uint color = 0)
    {
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (RowHeight - ImGui.GetTextLineHeight()) / 2 - ImGui.GetStyle().CellPadding.Y);
        if (color == 0) ImGui.TextUnformatted(text);
        else Colored(text, color);
    }

    static void Colored(string text, uint color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    static uint PlayerColor(HuntPlayer p) =>
        Overlay.ToImGui(Config.Colors[Math.Clamp(p.ColorIndex, 0, Config.Colors.Length - 1)] | 0xFF000000);

    static string QuestTitle(HuntRecord r) => r.QuestName ?? QuestNames.Title(r.QuestId);

    static string Hunters(HuntRecord r) => r.Players.Length == 1 ? "solo" : r.Players.Length.ToString(Invariant) + " hunters";

    static string StatusLabel(string status) => status switch
    {
        "Success" => "Cleared",
        "Fail" => "Failed",
        "Quit" => "Abandoned",
        _ => "Ended",
    };

    static uint StatusColor(string status) => status switch
    {
        "Success" => Green,
        "Fail" => Red,
        "Quit" => Yellow,
        _ => Gray,
    };

    static string Number(double value) => Math.Round(value).ToString("N0", Invariant);

    static string Duration(double seconds)
    {
        long total = (long)Math.Max(0, Math.Round(seconds));
        return total >= 3600
            ? string.Format(Invariant, "{0}:{1:00}:{2:00}", total / 3600, total / 60 % 60, total % 60)
            : string.Format(Invariant, "{0}:{1:00}", total / 60, total % 60);
    }

    static double NiceStep(double max, int lines)
    {
        double raw = max / lines;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double normalized = raw / magnitude;
        double nice = normalized <= 1 ? 1 : normalized <= 2 ? 2 : normalized <= 5 ? 5 : 10;
        return nice * magnitude;
    }

    static double NiceTimeStep(double max)
    {
        foreach (double step in (double[])[15, 30, 60, 120, 300, 600, 900, 1800])
        {
            if (max / step <= 8) return step;
        }
        return 3600;
    }
}
