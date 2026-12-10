using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Hexa.NET.ImGui;
using static HunterSlice.Theme;
using static HunterSlice.Widgets;

namespace HunterSlice;

// window with the finished hunts, opened from the settings, shown while the REFramework menu is open
static class HistoryWindow
{
    const float ListWidth = 330, RowHeight = 34, HeaderHeight = 30, IconSize = 22, WeaponColumn = 32, BarInset = 8, CardHeight = 60, CardGap = 6, SparkWidth = 64;
    static readonly int[] DpsWindows = [10, 30, 60];
    static readonly string[] WindowLabels = ["10 s", "30 s", "60 s"], ModeLabels = ["DPS", "Total"];
    static readonly string[] TabLabels = ["Overview", "Damage breakdown", "Buffs & skills"];
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    static readonly Stopwatch s_clock = Stopwatch.StartNew();

    public static bool Open;
    static HuntRecord s_selected;
    static bool s_showDps = true;
    static int s_dpsWindow = 30;
    static int s_tab;
    static double s_deleteArmedUntil;
    static HuntRecord[] s_summaryOf;
    static int s_cleared;
    static double s_huntingTime;

    public static void Render()
    {
        if (!Open || !Host.IsDrawingUI) return;
        var records = HistoryStore.Records;
        if (s_selected == null || Array.IndexOf(records, s_selected) < 0) s_selected = records.Length > 0 ? records[^1] : null;

        ImGui.SetNextWindowSize(new Vector2(980, 640), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(720, 420), new Vector2(float.MaxValue, float.MaxValue));
        bool open = true;
        Theme.Push();
        if (ImGui.Begin("HunterSlice - Hunt history###hunter_slice_history", ref open, ImGuiWindowFlags.NoCollapse))
        {
            DrawList(records);
            ImGui.SameLine(0, 16);
            DrawDetail(s_selected);
        }
        ImGui.End();
        Theme.Pop();
        if (!open) Open = false;
    }

    static void DrawList(HuntRecord[] records)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Panel);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 12));
        ImGui.BeginChild("list", new Vector2(ListWidth, 0), ImGuiChildFlags.AlwaysUseWindowPadding);
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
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
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 4);
        Title(records.Length == 1 ? "1 hunt" : records.Length.ToString(Invariant) + " hunts", 19);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 4);
        Colored(string.Format(Invariant, "{0} cleared, {1:F2} hours spent hunting", s_cleared, s_huntingTime / 3600), Hint);
        ImGui.Spacing();

        if (!HistoryStore.Loaded)
        {
            Colored("Loading...", Hint);
        }
        else if (records.Length == 0)
        {
            ImGui.PushTextWrapPos(0);
            Colored("No hunts yet. Every finished quest is saved here automatically.", Hint);
            ImGui.PopTextWrapPos();
        }

        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, CardGap));
        ImGui.BeginChild("rows", Vector2.Zero);
        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(records.Length, CardHeight + CardGap);
        while (clipper.Step())
        {
            for (int row = clipper.DisplayStart; row < clipper.DisplayEnd; row++)
            {
                int i = records.Length - 1 - row;
                ImGui.PushID(i);
                DrawRow(records[i]);
                ImGui.PopID();
            }
        }
        clipper.End();
        clipper.Destroy();
        ImGui.EndChild();
        ImGui.PopStyleVar();
        ImGui.EndChild();
    }

    static void DrawRow(HuntRecord r)
    {
        const float pad = 12, iconSize = 18;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        float w = ImGui.GetContentRegionAvail().X;
        if (ImGui.InvisibleButton("##hunt", new Vector2(w, CardHeight))) s_selected = r;
        bool selected = r == s_selected;
        float hover = Fade(ImGui.GetItemID(), ImGui.IsItemHovered());

        dl.AddRectFilled(pos, pos + new Vector2(w, CardHeight), selected ? SurfaceHover : Mix(Alpha(Surface, 0x90), SurfaceHover, hover), 8);
        if (selected) dl.AddRectFilled(pos + new Vector2(0, 12), pos + new Vector2(3, CardHeight - 12), Accent, 1.5f);

        string date = r.EndedAt.ToLocalTime().ToString("MMM d, HH:mm", Invariant);
        float dateW = Measure(Overlay.BodyFont, 12.5f, date).X;
        Draw(dl, Overlay.BodyFont, 12.5f, new Vector2(pos.X + w - pad - dateW, pos.Y + 11), Hint, date);
        Draw(dl, Overlay.MediumFont, 15, new Vector2(pos.X + pad, pos.Y + 9), TextColor, QuestTitle(r), w - pad * 2 - dateW - 8);

        float y = pos.Y + 33, x = pos.X + pad;
        float sparkX = pos.X + w - pad - SparkWidth;
        WithFont(Overlay.MediumFont, 12, () => x += Pill(dl, new Vector2(x, y), StatusLabel(r.Status), StatusColor(r.Status)) + 8);
        string duration = Duration(r.Duration);
        Draw(dl, Overlay.BodyFont, 12.5f, new Vector2(x, y + 1), Hint, duration);
        x += Measure(Overlay.BodyFont, 12.5f, duration).X + 10;
        for (int k = 0; k < r.Players.Length; k++)
        {
            if (x + iconSize > sparkX - 8)
            {
                Draw(dl, Overlay.BodyFont, 12.5f, new Vector2(x, y + 1), Hint, "+" + (r.Players.Length - k).ToString(Invariant));
                break;
            }
            Overlay.WeaponIcon(dl, r.Players[k].Weapon, x, y - 1, iconSize);
            x += iconSize + 2;
        }
        Sparkline(dl, new Vector2(sparkX, y - 4), new Vector2(SparkWidth, 22), r.Spark, Mix(Hint, Accent, selected ? 1 : 0.35f + hover * 0.65f));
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

        Title(QuestTitle(r), 25);
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        float pill = 0;
        WithFont(Overlay.MediumFont, 12.5f, () => pill = Pill(dl, pos + new Vector2(0, 1), StatusLabel(r.Status), StatusColor(r.Status)));
        string date = r.EndedAt.ToLocalTime().ToString("dddd, MMMM d yyyy, HH:mm", Invariant);
        float dateX = pos.X + ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(date).X;
        if (Location(r) is string location) dl.AddText(pos + new Vector2(pill + 10, 2), TextColor, Fit(location, dateX - pos.X - pill - 26));
        dl.AddText(new Vector2(dateX, pos.Y + 2), Hint, date);
        ImGui.Dummy(new Vector2(0, ImGui.GetTextLineHeight() + 6));
        ImGui.Spacing();

        long total = r.TotalDamage;
        double teamDps = 0;
        foreach (var p in r.Players) teamDps += Dps(r, p);
        Cards([
            ("Duration", Duration(r.Duration), 0),
            ("Total DPS", teamDps.ToString("F1", Invariant), 0),
            ("Total damage", Number(total), 0),
            ("Hunters", r.Players.Length.ToString(Invariant), 0),
            ("Carts", r.MaxDeaths > 0 ? r.Deaths.ToString(Invariant) + " / " + r.MaxDeaths.ToString(Invariant) : r.Deaths.ToString(Invariant),
                r.Deaths > 0 ? (r.MaxDeaths > 0 && r.Deaths >= r.MaxDeaths ? Red : Yellow) : 0),
        ]);
        ImGui.Spacing();
        ImGui.Spacing();

        var detail = HistoryStore.Detail(r);
        float footer = ImGui.GetFrameHeightWithSpacing();
        s_tab = Tabs("tab", TabLabels, s_tab);
        if (s_tab == 0)
        {
            DrawOverview(r, detail, total, footer);
        }
        else
        {
            ImGui.BeginChild("tab_content", new Vector2(0, ImGui.GetContentRegionAvail().Y - footer));
            if (s_tab == 1) DrawBreakdown(r, detail);
            else DrawBuffs(r, detail);
            ImGui.EndChild();
        }
        DrawDelete(r);
        ImGui.EndChild();
    }

    static void DrawOverview(HuntRecord r, HuntDetail detail, long total, float footer)
    {
        var chart = Chart(r, detail);
        DrawPlayers(r, chart.Players, total);
        ImGui.Spacing();
        ImGui.Spacing();
        DrawChart(chart, ImGui.GetContentRegionAvail().Y - footer);
    }

    static void Cards((string Label, string Value, uint Color)[] cards)
    {
        const float gap = 10, height = 62;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        float width = ImGui.GetContentRegionAvail().X;
        float cardW = (width - gap * (cards.Length - 1)) / cards.Length;
        for (int i = 0; i < cards.Length; i++)
        {
            var min = pos + new Vector2(i * (cardW + gap), 0);
            dl.AddRectFilled(min, min + new Vector2(cardW, height), Surface, 8);
            Draw(dl, Overlay.MediumFont, 12, min + new Vector2(12, 9), Hint, cards[i].Label.ToUpperInvariant(), cardW - 20);
            Draw(dl, Overlay.TitleFont, 21, min + new Vector2(12, 28), cards[i].Color != 0 ? cards[i].Color : TextColor, cards[i].Value, cardW - 20);
        }
        ImGui.Dummy(new Vector2(width, height));
    }

    static void DrawPlayers(HuntRecord r, HuntPlayer[] players, long total)
    {
        BeginCard();
        var flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX;
        if (ImGui.BeginTable("players", 9, flags))
        {
            ImGui.TableSetupColumn("##weapon", ImGuiTableColumnFlags.WidthFixed, WeaponColumn);
            ImGui.TableSetupColumn("Hunter", ImGuiTableColumnFlags.WidthStretch, 1.4f);
            ImGui.TableSetupColumn("HR", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Damage", ImGuiTableColumnFlags.WidthStretch, 1.6f);
            ImGui.TableSetupColumn("Share", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("DPS", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Attack", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Element", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Affinity", ImGuiTableColumnFlags.WidthFixed);
            HeaderRow(("", false), ("Hunter", false), ("HR", true), ("Damage", false), ("Share", true), ("DPS", true),
                ("Attack", true), ("Element", true), ("Affinity", true));

            int top = players.Length > 0 ? Math.Max(1, players[0].Damage) : 1;
            var dl = ImGui.GetWindowDrawList();
            foreach (var p in players)
            {
                ImGui.TableNextRow(ImGuiTableRowFlags.None, RowHeight);

                ImGui.TableNextColumn();
                var pos = ImGui.GetCursorScreenPos();
                float rowTop = RowTop();
                dl.AddRectFilled(new Vector2(pos.X, rowTop + 8), new Vector2(pos.X + 3, rowTop + RowHeight - 8), PlayerColor(p), 1.5f);
                Overlay.WeaponIcon(dl, p.Weapon, pos.X + 9, rowTop + (RowHeight - IconSize) / 2, IconSize);

                ImGui.TableNextColumn();
                Cell(p.Name);
                if (p.IsUser || p.IsNpc)
                {
                    ImGui.SameLine(0, 6);
                    Colored(p.IsUser ? "(you)" : "(support)", Hint);
                }
                if (Presence(p) is string presence)
                {
                    ImGui.SameLine(0, 6);
                    Colored(presence, Hint);
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip("time in the quest");
                }

                ImGui.TableNextColumn();
                CellRight(p.IsNpc ? "-" : p.HunterRank.ToString(Invariant), p.IsNpc ? Hint : 0);

                ImGui.TableNextColumn();
                pos = ImGui.GetCursorScreenPos();
                float bar = Math.Max(3, ImGui.GetContentRegionAvail().X * Math.Max(0, p.Damage) / top);
                dl.AddRectFilled(new Vector2(pos.X, rowTop + BarInset), new Vector2(pos.X + bar, rowTop + RowHeight - BarInset), Alpha(PlayerColor(p), 0x59), 4);
                ImGui.SetCursorScreenPos(pos + new Vector2(10, 0));
                Cell(Number(p.Damage));

                ImGui.TableNextColumn();
                CellRight((total > 0 ? p.Damage * 100.0 / total : 0).ToString("F1", Invariant) + " %");
                ImGui.TableNextColumn();
                CellRight(Dps(r, p).ToString("F1", Invariant));
                ImGui.TableNextColumn();
                CellRight(p.IsNpc || p.Attack == null ? "-" : p.Attack.Value.ToString("F0", Invariant), p.IsNpc ? Hint : 0);
                ImGui.TableNextColumn();
                CellRight(p.IsNpc || p.Element == null ? "-" : p.Element.Value.ToString("F0", Invariant), p.IsNpc ? Hint : 0);
                ImGui.TableNextColumn();
                CellRight(p.IsNpc || p.Affinity == null ? "-" : p.Affinity.Value.ToString("F0", Invariant) + " %", p.IsNpc ? Hint : 0);
            }
            ImGui.EndTable();
        }
        EndCard();
    }

    static void DrawDelete(HuntRecord r)
    {
        double now = s_clock.Elapsed.TotalSeconds;
        bool armed = now < s_deleteArmedUntil;
        string label = armed ? "Click again to delete" : "Delete hunt";
        var size = ImGui.CalcTextSize(label) + new Vector2(24, ImGui.GetStyle().FramePadding.Y * 2);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - size.X);
        var pos = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.InvisibleButton("delete", size);
        float hover = Fade(ImGui.GetItemID(), ImGui.IsItemHovered());
        var dl = ImGui.GetWindowDrawList();
        if (armed) dl.AddRectFilled(pos, pos + size, Red, 6);
        else
        {
            dl.AddRectFilled(pos, pos + size, Alpha(Red, (uint)(0x30 * hover)), 6);
            dl.AddRect(pos, pos + size, Mix(Rule, Red, hover), 6);
        }
        dl.AddText(pos + new Vector2(12, ImGui.GetStyle().FramePadding.Y), armed ? 0xFFFFFFFF : Mix(Hint, Red, hover), label);
        if (!clicked) return;
        if (armed)
        {
            HistoryStore.Delete(r);
            s_selected = null;
            s_deleteArmedUntil = 0;
        }
        else
        {
            s_deleteArmedUntil = now + 3;
        }
    }

    // the divisor the meter uses for the chosen "DPS counted from" setting, so history and overlay agree
    static double Dps(HuntRecord r, HuntPlayer p)
    {
        if (p.JoinedAt is not double joined) return p.Dps;
        double end = p.Stints is { Length: >= 2 } stints && stints[^1] >= 0 ? stints[^1] : r.Duration;
        double start = Config.DpsStrategy switch
        {
            "RelativeToQuest" => 0,
            "RelativeToFirstHit" => p.FirstHitAt is double hit && hit >= 0 ? hit : joined,
            _ => joined,
        };
        return p.Damage / Math.Max(1, end - Math.Min(end, start));
    }

    const int InvestigationId = 391;

    // investigations share one mission and are only titled "Investigation", the target names them
    static string QuestTitle(HuntRecord r) =>
        r.QuestId == InvestigationId && r.Target != null ? r.Target + " Investigation" : r.QuestName ?? QuestNames.Title(r.QuestId);

    static string Location(HuntRecord r)
    {
        string target = r.QuestId == InvestigationId ? null : r.Target;
        if (target != null && r.Stage != null) return target + ", " + r.Stage;
        return target ?? r.Stage;
    }

    // what the graph needs that only changes with the hunt, its details or the graph mode
    sealed class ChartData
    {
        public HuntRecord Record;
        public HuntDetail Detail;
        public bool Dps;
        public int Window;
        public HuntPlayer[] Players;
        public BuffStat[] Buffs;
        public (float[] X, float[] Y, int[] Segment)[] Series; // null while the details load
        public double MaxX, MaxY, StepY;
        public int PeakSeries = -1, PeakIndex = -1;
        public readonly List<(double Time, int Player, bool Join)> Events = [];
    }

    static ChartData s_chart;

    static ChartData Chart(HuntRecord r, HuntDetail detail)
    {
        var c = s_chart;
        if (c != null && c.Record == r && c.Detail == detail && c.Dps == s_showDps && c.Window == s_dpsWindow) return c;
        var order = new int[r.Players.Length];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) => r.Players[b].Damage.CompareTo(r.Players[a].Damage));
        c = new ChartData
        {
            Record = r,
            Detail = detail,
            Dps = s_showDps,
            Window = s_dpsWindow,
            Players = Array.ConvertAll(order, i => r.Players[i]),
            Buffs = ChartBuffs(detail?.Combat, r.Duration),
        };
        for (int i = 0; i < c.Players.Length; i++)
        {
            var stints = c.Players[i].Stints;
            if (stints == null) continue;
            for (int k = 0; k + 1 < stints.Length; k += 2)
            {
                if (stints[k] > HistoryStore.JoinGraceSeconds) c.Events.Add((stints[k], i, true));
                if (stints[k + 1] >= 0) c.Events.Add((stints[k + 1], i, false));
            }
        }
        var timelines = detail?.Timelines;
        if (timelines != null)
        {
            c.Series = new (float[], float[], int[])[order.Length];
            double maxY = 1, maxX = Math.Max(1, r.Duration);
            for (int i = 0; i < order.Length; i++)
            {
                var s = Series(c.Players[i], order[i] < timelines.Length ? timelines[order[i]] : []);
                c.Series[i] = s;
                if (s.X.Length > 0) maxX = Math.Max(maxX, s.X[^1]);
                for (int k = 0; k < s.Y.Length; k++)
                {
                    maxY = Math.Max(maxY, s.Y[k]);
                    if (c.PeakSeries < 0 || s.Y[k] > c.Series[c.PeakSeries].Y[c.PeakIndex]) (c.PeakSeries, c.PeakIndex) = (i, k);
                }
            }
            c.StepY = NiceStep(maxY, 4);
            c.MaxY = Math.Ceiling(maxY / c.StepY) * c.StepY;
            c.MaxX = maxX;
        }
        s_chart = c;
        return c;
    }

    static void DrawChart(ChartData c, float height)
    {
        var players = c.Players;
        var buffs = c.Buffs;
        ImGui.AlignTextToFramePadding();
        Title("Damage over time", 16);
        var lanes = Array.FindAll(buffs, b => ShowGroup(b.Group));
        if (buffs.Length > 0)
        {
            ImGui.SameLine(0, 16);
            GroupChip(buffs, "Skills", ref Config.HistorySkills);
            GroupChip(buffs, "Items", ref Config.HistoryItems);
            GroupChip(buffs, "Songs", ref Config.HistorySongs);
        }
        float controls = SegmentedWidth(ModeLabels) + (s_showDps ? SegmentedWidth(WindowLabels) + 8 : 0);
        ImGui.SameLine(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - controls);
        if (s_showDps)
        {
            s_dpsWindow = DpsWindows[Segmented("window", WindowLabels, Math.Max(0, Array.IndexOf(DpsWindows, s_dpsWindow)))];
            ImGui.SameLine(0, 8);
        }
        s_showDps = Segmented("mode", ModeLabels, s_showDps ? 0 : 1) == 0;

        height -= ImGui.GetFrameHeightWithSpacing();
        if (height < 80) return;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        float width = ImGui.GetContentRegionAvail().X;
        dl.AddRectFilled(pos, pos + new Vector2(width, height), Surface, 8);
        ImGui.Dummy(new Vector2(width, height));
        bool hovered = ImGui.IsItemHovered();
        if (c.Series == null || c.Series.Length == 0)
        {
            string text = c.Series == null ? "Loading graph..." : "No graph data for this hunt";
            dl.AddText(pos + (new Vector2(width, height) - ImGui.CalcTextSize(text)) / 2, Hint, text);
            return;
        }

        var series = c.Series;
        var colors = Array.ConvertAll(players, PlayerColor);
        double maxX = c.MaxX, maxY = c.MaxY, stepY = c.StepY;
        float labelW = ImGui.CalcTextSize(Number(maxY)).X;
        float line = ImGui.GetTextLineHeight();
        var min = pos + new Vector2(labelW + 18, 10);
        float lanesH = lanes.Length > 0 ? lanes.Length * LaneStep + 4 : 0;
        var max = pos + new Vector2(width - 14, height - line - 10 - lanesH);
        float plotW = max.X - min.X, plotH = max.Y - min.Y;
        if (plotW < 20 || plotH < 20) return;
        float X(double t) => min.X + (float)(t / maxX) * plotW;
        float Y(double v) => max.Y - (float)(v / maxY) * plotH;

        for (double v = 0; v <= maxY + stepY / 2; v += stepY)
        {
            float y = Y(v);
            dl.AddLine(new Vector2(min.X, y), new Vector2(max.X, y), v == 0 ? Rule : Alpha(Rule, 0x80));
            string label = Number(v);
            dl.AddText(new Vector2(min.X - 8 - ImGui.CalcTextSize(label).X, y - line / 2), Hint, label);
        }
        double stepX = NiceTimeStep(maxX);
        for (double t = 0; t <= maxX + 0.01; t += stepX)
        {
            string label = Duration(t);
            float w = ImGui.CalcTextSize(label).X;
            dl.AddText(new Vector2(Math.Clamp(X(t) - w / 2, min.X - w / 2, max.X - w), max.Y + 4 + lanesH), Hint, label);
        }

        dl.PushClipRect(min - new Vector2(2, 2), max + new Vector2(2, 2), true);
        float fill = series.Length > 1 ? 0.12f : 0.2f;
        for (int i = series.Length - 1; i >= 0; i--)
            Area(dl, series[i], min, max, maxX, maxY, Overlay.PlotFill(players[i].ColorIndex, fill));
        for (int i = series.Length - 1; i >= 0; i--) Lines(dl, series[i], min, max, maxX, maxY, colors[i]);
        dl.PopClipRect();

        if (s_showDps && c.PeakSeries >= 0 && series[c.PeakSeries].Y[c.PeakIndex] > 0)
        {
            var peak = new Vector2(X(series[c.PeakSeries].X[c.PeakIndex]), Y(series[c.PeakSeries].Y[c.PeakIndex]));
            uint color = colors[c.PeakSeries];
            dl.AddCircleFilled(peak, 6, Surface);
            dl.AddCircle(peak, 6, color, 0, 2);
            string label = "peak " + Number(series[c.PeakSeries].Y[c.PeakIndex]) + " /s";
            var size = ImGui.CalcTextSize(label) + new Vector2(12, 4);
            var at = new Vector2(Math.Clamp(peak.X - size.X / 2, min.X, max.X - size.X), Math.Max(min.Y, peak.Y - size.Y - 10));
            dl.AddRectFilled(at, at + size, Alpha(Background, 0xE0), size.Y / 2);
            dl.AddText(at + new Vector2(6, 2), color, label);
        }

        // joins and leaves: a line in the hunter's color with a filled (joined) or hollow (left) dot on top
        var events = c.Events;
        foreach (var e in events)
        {
            float x = X(e.Time);
            uint color = colors[e.Player];
            dl.AddLine(new Vector2(x, min.Y + 4), new Vector2(x, max.Y), (color & 0x00FFFFFF) | 0x90000000, 1.5f);
            if (e.Join) dl.AddCircleFilled(new Vector2(x, min.Y + 4), 4, color);
            else
            {
                dl.AddCircleFilled(new Vector2(x, min.Y + 4), 4, Surface);
                dl.AddCircle(new Vector2(x, min.Y + 4), 4, color, 0, 1.5f);
            }
        }

        for (int k = 0; k < lanes.Length; k++)
        {
            float y = max.Y + 5 + k * LaneStep;
            uint color = GroupColor(lanes[k].Group);
            dl.AddRectFilled(new Vector2(min.X, y), new Vector2(max.X, y + LaneHeight), (color & 0x00FFFFFF) | 0x22000000, 1);
            var segments = lanes[k].Segments;
            for (int i = 0; i + 1 < segments.Length; i += 2)
                dl.AddRectFilled(new Vector2(X(segments[i]), y), new Vector2(Math.Max(X(segments[i + 1]), X(segments[i]) + 1), y + LaneHeight), color, 1);
        }

        var mouse = ImGui.GetMousePos();
        if (!hovered || mouse.X < min.X || mouse.X > max.X) return;
        double time = (mouse.X - min.X) / plotW * maxX;
        dl.AddLine(new Vector2(mouse.X, min.Y), new Vector2(mouse.X, max.Y + lanesH), Alpha(TextColor, 0x50));
        ImGui.BeginTooltip();
        Title(Duration(time), 15);
        foreach (var lane in lanes)
        {
            if (ActiveAt(lane, time)) Colored(lane.Name, GroupColor(lane.Group));
        }
        double tolerance = 6 / plotW * maxX;
        foreach (var e in events)
        {
            if (Math.Abs(e.Time - time) <= tolerance)
                Colored(players[e.Player].Name + (e.Join ? " joined at " : " left at ") + Duration(e.Time), colors[e.Player]);
        }
        for (int i = 0; i < players.Length; i++)
        {
            if (!Present(players[i], time)) continue;
            int k = Nearest(series[i].X, time);
            if (k < 0) continue;
            var point = new Vector2(X(series[i].X[k]), Y(series[i].Y[k]));
            dl.AddCircleFilled(point, 5, Surface);
            dl.AddCircleFilled(point, 3.5f, colors[i]);
            Colored(players[i].Name + ":  " + Number(series[i].Y[k]) + (s_showDps ? " /s" : ""), colors[i]);
        }
        ImGui.EndTooltip();
    }

    static (float[] X, float[] Y, int[] Segment) Series(HuntPlayer p, float[] timeline)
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
        return (xs, ys, segment);
    }

    static Vector2 Point((float[] X, float[] Y, int[] Segment) s, int k, Vector2 min, Vector2 max, double maxX, double maxY) =>
        new(min.X + (float)(s.X[k] / maxX) * (max.X - min.X), max.Y - (float)(s.Y[k] / maxY) * (max.Y - min.Y));

    // filled area under one series as plain quads written straight into the vertex buffer, nothing to triangulate
    static void Area(ImDrawListPtr dl, (float[] X, float[] Y, int[] Segment) s, Vector2 min, Vector2 max, double maxX, double maxY, uint color)
    {
        int quads = 0;
        for (int k = 1; k < s.X.Length; k++)
        {
            if (s.Segment[k] == s.Segment[k - 1]) quads++;
        }
        if (quads == 0) return;
        var uv = ImGui.GetFontTexUvWhitePixel();
        dl.PrimReserve(quads * 6, quads * 6);
        for (int k = 1; k < s.X.Length; k++)
        {
            if (s.Segment[k] != s.Segment[k - 1]) continue;
            var a = Point(s, k - 1, min, max, maxX, maxY);
            var b = Point(s, k, min, max, maxX, maxY);
            var a0 = new Vector2(a.X, max.Y);
            var b0 = new Vector2(b.X, max.Y);
            dl.PrimVtx(a, uv, color);
            dl.PrimVtx(b, uv, color);
            dl.PrimVtx(b0, uv, color);
            dl.PrimVtx(a, uv, color);
            dl.PrimVtx(b0, uv, color);
            dl.PrimVtx(a0, uv, color);
        }
    }

    static Vector2[] s_line = new Vector2[256];

    // one polyline per stint instead of a line per sample
    static unsafe void Lines(ImDrawListPtr dl, (float[] X, float[] Y, int[] Segment) s, Vector2 min, Vector2 max, double maxX, double maxY, uint color)
    {
        int start = 0;
        while (start < s.X.Length)
        {
            int end = start;
            while (end + 1 < s.X.Length && s.Segment[end + 1] == s.Segment[start]) end++;
            int count = end - start + 1;
            if (count >= 2)
            {
                if (s_line.Length < count) s_line = new Vector2[count];
                for (int k = 0; k < count; k++) s_line[k] = Point(s, start + k, min, max, maxX, maxY);
                fixed (Vector2* p = s_line) dl.AddPolyline(p, count, color, ImDrawFlags.None, 2);
            }
            start = end + 1;
        }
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
            double join = stints[k] <= HistoryStore.JoinGraceSeconds ? 0 : stints[k];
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
            bool fromStart = stints[k] <= HistoryStore.JoinGraceSeconds, toEnd = stints[k + 1] < 0;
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

    static bool ShowGroup(string group) => group switch
    {
        "Items" => Config.HistoryItems,
        "Songs" => Config.HistorySongs,
        "Skills" => Config.HistorySkills,
        _ => false,
    };

    static void GroupChip(BuffStat[] buffs, string group, ref bool value)
    {
        if (!Array.Exists(buffs, b => b.Group == group)) return;
        if (Chip("##lanes_" + group, group, value))
        {
            value = !value;
            Config.MarkChanged();
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("show your " + group.ToLowerInvariant() + " as lanes under the graph");
        ImGui.SameLine(0, 6);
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
        if (s_rowsFor == c && s_rowsVersion == GameTexts.Version) return s_rows;
        s_rowsFor = c;
        s_rowsVersion = GameTexts.Version;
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
            case MotionKind.EchoWave: return GameTexts.EchoWave(m.Guide);
        }
        string type = m.Type ?? "";
        int special = m.Weapon == LightBowgun ? type switch { "cCatchAmmoShoot" => 1, "cSetBomb" => 0, _ => -1 } : -1;
        if (special >= 0 && GameTexts.SpecialAmmo(special) is string ammo) return ammo;
        if (m.Role is ItemRole.Ammo or ItemRole.RapidAmmo)
        {
            string item = GameTexts.Item(m.Item);
            if (type.Contains("Variable") || type.Contains("StepDodge")) return item + " - " + ActionName(m, all, true);
            return m.Role == ItemRole.RapidAmmo ? item + " Rapid fire" : item;
        }
        string name = ActionName(m, all, true);
        return m.Role == ItemRole.Coating ? name + " [" + GameTexts.Item(m.Item) + "]" : name;
    }

    static string ActionName(MotionStat m, List<MotionStat> all, bool siblings)
    {
        string name = GameTexts.Attack(m.Guide) ?? GameTexts.Attack(m.SubGuide);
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

    // text vertically centered in a table row of RowHeight
    static void Cell(string text, uint color = 0)
    {
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (RowHeight - ImGui.GetTextLineHeight()) / 2 - ImGui.GetStyle().CellPadding.Y);
        if (color == 0) ImGui.TextUnformatted(text);
        else Colored(text, color);
    }

    static void CellRight(string text, uint color = 0)
    {
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X));
        Cell(text, color);
    }

    static float RowTop() => ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().CellPadding.Y;

    // small uppercase column titles in a plain row, so they count for the width of fixed columns
    static void HeaderRow(params (string Label, bool Right)[] columns)
    {
        ImGui.TableNextRow(ImGuiTableRowFlags.None, HeaderHeight);
        var dl = ImGui.GetWindowDrawList();
        for (int i = 0; i < columns.Length; i++)
        {
            ImGui.TableSetColumnIndex(i);
            if (columns[i].Label == "") continue;
            string text = columns[i].Label.ToUpperInvariant();
            var size = Measure(Overlay.MediumFont, 13, text);
            var pos = ImGui.GetCursorScreenPos();
            float x = columns[i].Right ? pos.X + Math.Max(0, ImGui.GetContentRegionAvail().X - size.X) : pos.X;
            Theme.Draw(dl, Overlay.MediumFont, 13, new Vector2(x, RowTop() + (HeaderHeight - size.Y) / 2), Hint, text);
            ImGui.Dummy(new Vector2(size.X, 1));
        }
    }

    // rounded surface behind the next item, sized after it is drawn
    static void BeginCard()
    {
        var dl = ImGui.GetWindowDrawList();
        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);
        ImGui.PushStyleColor(ImGuiCol.TableBorderLight, Alpha(Rule, 0xA0));
    }

    static void EndCard()
    {
        ImGui.PopStyleColor();
        var dl = ImGui.GetWindowDrawList();
        dl.ChannelsSetCurrent(0);
        dl.AddRectFilled(ImGui.GetItemRectMin(), ImGui.GetItemRectMax() + new Vector2(0, 4), Surface, 8);
        dl.ChannelsMerge();
        ImGui.Dummy(new Vector2(0, 4));
    }

    static void Colored(string text, uint color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    static uint PlayerColor(HuntPlayer p) =>
        Overlay.ToImGui(Config.Colors[Math.Clamp(p.ColorIndex, 0, Config.Colors.Length - 1)] | 0xFF000000);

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

    // the game's clock format, 3'19"45
    static string Duration(double seconds)
    {
        long centis = (long)Math.Max(0, Math.Floor(seconds * 100));
        return string.Format(Invariant, "{0}'{1:00}\"{2:00}", centis / 6000, centis / 100 % 60, centis % 100);
    }
}
