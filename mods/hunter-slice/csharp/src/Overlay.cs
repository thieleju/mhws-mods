using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using Hexa.NET.ImGui;

namespace HunterSlice;

static class Overlay
{
    const uint Gray = 0x3A3E40, Gray200 = 0x1D2022, Gray300 = 0x191C1E;
    const uint White = 0xFFFFFF, White50 = 0xE9EAEA, White100 = 0xD3D4D5, White400 = 0x929495, White500 = 0x7C7E80;
    const uint Green = 0x1ACA65, Yellow = 0xF6A522, LightViolet300 = 0xB085FF, Red = 0xF41162;
    const float GradientEnd = 1 / 1.2f;
    const float PlotStep = 3;
    const int FillEvery = 4;
    const double NoticeSeconds = 20;
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    static readonly string[] WeaponIcons =
    [
        "greatsword", "swordandshield", "dualblades", "longsword", "hammer", "huntinghorn", "lance",
        "gunlance", "switchaxe", "chargeblade", "insectglaive", "bow", "heavybowgun", "lightbowgun",
    ];

    public static string Error;
    public static string FontStatus = "not loaded";
    public static int IconErrors;
    public static double DrawMs = -1;

    static readonly Stopwatch s_clock = Stopwatch.StartNew();
    static double s_noticeUntil = -1;
    static float s_opacity = 1;
    static Vector4 s_bounds;
    static Vector2? s_drag;
    static bool s_dragMissed;

    static bool s_fontsLoaded;
    static ImFontPtr s_regular, s_medium, s_semibold;
    static readonly Dictionary<string, int[]> s_icons = [];

    public static int IconCount => s_icons.Count;

    public static void Render(Frame frame)
    {
        HandleDrag();
        EnsureFonts();
        if (!Config.Enabled || !Config.ShowOverlay && !Config.MoveMode) return;
        if (Config.MoveMode) frame = Preview.Get();
        bool measure = Backend.DebugRequested;
        if (!measure) DrawMs = -1;
        long start = measure ? Stopwatch.GetTimestamp() : 0;
        var dl = ImGui.GetBackgroundDrawList();

        if (frame.UnsupportedVersion != "")
        {
            double now = s_clock.Elapsed.TotalSeconds;
            if (s_noticeUntil < 0) s_noticeUntil = now + NoticeSeconds;
            if (now < s_noticeUntil)
            {
                DrawNotice(dl, [
                    "HunterSlice: game version " + frame.UnsupportedVersion + " is not supported yet",
                    "No address map MonsterHunterWilds." + frame.UnsupportedVersion + ".map found.",
                    "Copy it from HunterPie's Address folder to reframework/data/hunter_slice/maps.",
                ]);
            }
            return;
        }
        if (!ShouldDraw(frame)) return;
        Draw(dl, frame);
        if (measure)
        {
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            DrawMs = DrawMs < 0 ? ms : DrawMs * 0.98 + ms * 0.02;
        }
    }

    static bool ShouldDraw(Frame frame)
    {
        if (Config.MoveMode) return true;
        if (frame.Status != "ok") return false;
        if (frame.ShowingResult) return true;
        if (Config.HideWhenUiOpen && frame.HudOpen) return false;
        if (Config.OnlyInHuntingZone && !(frame.InHuntingZone || frame.InQuest)) return false;
        return true;
    }

    static void HandleDrag()
    {
        if (!Config.MoveMode)
        {
            s_drag = null;
            s_dragMissed = false;
            return;
        }
        // REFramework does not always pass the mouse to ImGui
        if (!Cursor.TryGet(out var mouse, out bool down))
        {
            mouse = ImGui.GetIO().MousePos;
            down = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        }
        if (down)
        {
            if (s_drag is Vector2 offset)
            {
                Config.X = (int)MathF.Floor(mouse.X - offset.X);
                Config.Y = (int)MathF.Floor(mouse.Y - offset.Y);
            }
            else if (!s_dragMissed)
            {
                var b = s_bounds;
                if (mouse.X >= b.X && mouse.X <= b.X + b.Z && mouse.Y >= b.Y && mouse.Y <= b.Y + b.W)
                    s_drag = new Vector2(mouse.X - Config.X, mouse.Y - Config.Y);
                else
                    s_dragMissed = true;
            }
        }
        else
        {
            if (s_drag != null) Config.MarkChanged();
            s_drag = null;
            s_dragMissed = false;
        }
    }

    public static void EnsureFonts()
    {
        if (s_fontsLoaded) return;
        s_fontsLoaded = true;
        string dir = Path.Combine(Plugin.ReframeworkDir, "fonts", "hunter_slice");
        var atlas = ImGui.GetIO().Fonts;
        string missing = null;
        ImFontPtr LoadFont(string file)
        {
            string path = Path.Combine(dir, file);
            if (!File.Exists(path))
            {
                missing ??= file;
                return ImGui.GetFont();
            }
            var config = ImGui.ImFontConfig();
            try
            {
                config.FontLoaderFlags = (uint)ImGuiFreeTypeLoaderFlags.LightHinting;
                config.PixelSnapH = true;
                return ImGui.AddFontFromFileTTF(atlas, path, 13f, config);
            }
            finally
            {
                config.Destroy();
            }
        }
        s_regular = LoadFont("WorkSans.ttf");
        s_medium = LoadFont("WorkSans-Medium.ttf");
        s_semibold = LoadFont("WorkSans-SemiBold.ttf");
        FontStatus = missing == null ? "Work Sans" : "fallback, missing reframework/fonts/hunter_slice/" + missing;
    }

    static uint Col(uint rgb, float alpha = 1)
    {
        uint a = (uint)Math.Clamp(MathF.Round(alpha * s_opacity * 255), 0, 255);
        return (a << 24) | ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF);
    }

    static uint ScaleRgb(uint rgb, float factor)
    {
        uint Channel(int shift) => (uint)MathF.Round(((rgb >> shift) & 0xFF) * factor) << shift;
        return Channel(16) | Channel(8) | Channel(0);
    }

    static readonly Dictionary<uint, uint> s_analogous = [];

    static uint Analogous(uint rgb)
    {
        if (s_analogous.TryGetValue(rgb, out uint cached)) return cached;
        float r = ((rgb >> 16) & 0xFF) / 255f, g = ((rgb >> 8) & 0xFF) / 255f, b = (rgb & 0xFF) / 255f;
        float max = MathF.Max(r, MathF.Max(g, b)), min = MathF.Min(r, MathF.Min(g, b));
        float l = (max + min) / 2, d = max - min, h = 0, s = 0;
        if (d > 0.00001f)
        {
            s = l < 0.5f ? d / (max + min) : d / (2 - max - min);
            if (max == r) h = (g - b) / d / 6;
            else if (max == g) h = (2 + (b - r) / d) / 6;
            else h = (4 + (r - g) / d) / 6;
            if (h < 0) h += 1;
        }
        h = (h * 360 - 41.5f) % 360 / 360;
        static float Hue(float v1, float v2, float vh)
        {
            if (vh < 0) vh += 1;
            if (vh > 1) vh -= 1;
            if (6 * vh < 1) return v1 + (v2 - v1) * 6 * vh;
            if (2 * vh < 1) return v2;
            if (3 * vh < 2) return v1 + (v2 - v1) * (2f / 3 - vh) * 6;
            return v1;
        }
        static uint Byte(float v) => (uint)MathF.Round(v * 255);
        float q = l < 0.5f ? l * (1 + s) : l + s - s * l, p = 2 * l - q;
        uint result = s < 0.00001f
            ? (Byte(l) << 16) | (Byte(l) << 8) | Byte(l)
            : (Byte(Hue(p, q, h + 1f / 3)) << 16) | (Byte(Hue(p, q, h)) << 8) | Byte(Hue(p, q, h - 1f / 3));
        s_analogous[rgb] = result;
        return result;
    }

    static (uint Rgb, float Alpha) PlayerColor(FramePlayer player)
    {
        uint argb = Config.Colors[Math.Clamp(player.ColorIndex, 0, Config.Colors.Length - 1)];
        return (argb & 0xFFFFFF, (argb >> 24) / 255f);
    }

    readonly record struct Run(string Text, float Size, ImFontPtr Font, uint Rgb, float Gap = 0);

    static float FontSize(float size) => MathF.Max(4, MathF.Round(size * Config.TextScale));

    static Vector2 Measure(ImFontPtr font, float size, string text)
    {
        ImGui.PushFont(font, FontSize(size));
        var result = ImGui.CalcTextSize(text);
        ImGui.PopFont();
        return result;
    }

    static float Ascent(ImFontPtr font, float size) => ImGui.GetFontBaked(font, FontSize(size)).Ascent;

    static void Text(ImDrawListPtr dl, ImFontPtr font, float size, float x, float top, uint col, string text)
    {
        ImGui.PushFont(font, FontSize(size));
        dl.AddText(new Vector2(MathF.Round(x), MathF.Round(top)), col, text);
        ImGui.PopFont();
    }

    static Vector2 MeasureRuns(Run[] runs, float s)
    {
        float w = 0, h = 0;
        foreach (var run in runs)
        {
            var size = Measure(run.Font, run.Size * s, run.Text);
            w += size.X + run.Gap * s;
            h = MathF.Max(h, size.Y);
        }
        return new Vector2(w, h);
    }

    static float RunsAscent(Run[] runs, float s)
    {
        float ascent = 0;
        foreach (var run in runs) ascent = MathF.Max(ascent, Ascent(run.Font, run.Size * s));
        return ascent;
    }

    static void DrawRuns(ImDrawListPtr dl, Run[] runs, float x, float baseline, float s)
    {
        foreach (var run in runs)
        {
            Text(dl, run.Font, run.Size * s, x, baseline - Ascent(run.Font, run.Size * s), Col(run.Rgb), run.Text);
            x += Measure(run.Font, run.Size * s, run.Text).X + run.Gap * s;
        }
    }

    static float CenteredBaseline(Run[] runs, float top, float height, float s) =>
        MathF.Round(top + (height - MeasureRuns(runs, s).Y) / 2 + RunsAscent(runs, s));

    static string Trim(ImFontPtr font, float size, string text, float maxWidth)
    {
        if (maxWidth <= 0) return "";
        if (Measure(font, size, text).X <= maxWidth) return text;
        var chars = new StringInfo(text);
        for (int n = chars.LengthInTextElements - 1; n >= 0; n--)
        {
            string candidate = chars.SubstringByTextElements(0, n) + "…";
            if (Measure(font, size, candidate).X <= maxWidth) return candidate;
        }
        return "";
    }

    static string FormatN0(double value) => Math.Round(value).ToString("N0", Invariant);

    static string FormatCapped(double value) => value > 9999 ? FormatN0(9999) + "+" : FormatN0(value);

    static string FormatHms(double seconds)
    {
        long total = (long)Math.Max(0, Math.Floor(seconds));
        return string.Format(Invariant, "{0:00}:{1:00}:{2:00}", total / 3600 % 24, total / 60 % 60, total % 60);
    }

    static void Rect(ImDrawListPtr dl, float x, float y, float w, float h, uint col, float rounding = 0) =>
        dl.AddRectFilled(new Vector2(x, y), new Vector2(x + w, y + h), col, rounding);

    static void Outline(ImDrawListPtr dl, float x, float y, float w, float h, uint col, float rounding = 0) =>
        dl.AddRect(new Vector2(x, y), new Vector2(x + w, y + h), col, rounding);

    static void Gradient(ImDrawListPtr dl, float x, float y, float w, float h, uint rgb, float alpha, bool vertical)
    {
        uint clear = Col(0, 0);
        uint end = Col(ScaleRgb(rgb, GradientEnd), alpha * GradientEnd);
        var p0 = new Vector2(x, y);
        var p1 = new Vector2(x + w, y + h);
        if (vertical) dl.AddRectFilledMultiColor(p0, p1, clear, clear, end, end);
        else dl.AddRectFilledMultiColor(p0, p1, clear, end, end, clear);
    }

    static void Triangle(ImDrawListPtr dl, float x, float top, float w, float h, bool up, uint col)
    {
        if (up) dl.AddTriangleFilled(new Vector2(x + w / 2, top), new Vector2(x + w, top + h), new Vector2(x, top + h), col);
        else dl.AddTriangleFilled(new Vector2(x, top), new Vector2(x + w, top), new Vector2(x + w / 2, top + h), col);
    }

    static void Draw(ImDrawListPtr dl, Frame frame)
    {
        s_opacity = Config.Opacity;
        float s = Config.Scale;
        float x = Config.X, y = Config.Y;
        float w = MathF.Round(Config.Width * s);
        float background = Config.BackgroundOpacity;

        var rows = new List<FramePlayer>(frame.Players.Length);
        foreach (var player in frame.Players)
        {
            if (player.IsUser || !Config.ShowOnlySelf) rows.Add(player);
        }

        float headerH = 28 * s, rowH = 40 * s, radius = 5 * s;
        float panelH = headerH + Math.Max(1, rows.Count) * rowH + 1;

        Rect(dl, x, y, w, panelH, Col(Gray200, background), radius);
        Rect(dl, x, y, w, headerH, Col(0, background * (1 - (Gray300 & 0xFF) / (float)(Gray200 & 0xFF))), radius);
        DrawHeader(dl, frame, x + 1, y + 1, w - 2, headerH - 1, s);

        float rowY = y + headerH;
        if (rows.Count == 0)
        {
            Rect(dl, x + 1, rowY, w - 2, 1, Col(Gray));
            string text = "Waiting for party data...";
            float th = Measure(s_regular, 12 * s, text).Y;
            Text(dl, s_regular, 12 * s, x + 10 * s, rowY + (rowH - th) / 2, Col(White500), text);
        }
        else
        {
            var columns = MeasureStatus(rows, rowH - 1, s);
            foreach (var row in rows)
            {
                DrawPlayer(dl, row, columns, x + 1, rowY, w - 2, rowH, s);
                rowY += rowH;
            }
        }
        Outline(dl, x, y, w, panelH, Col(Gray), radius);

        float totalH = panelH + 1;
        if (Config.ShowPlot && rows.Count > 0)
        {
            float plotY = y + panelH + 2;
            float plotH = (120 + 4) * s + 2;
            Rect(dl, x, plotY, w, plotH, Col(Gray300, background), radius);
            Outline(dl, x, plotY, w, plotH, Col(Gray), radius);
            DrawPlot(dl, frame, rows, x + 1 + 2 * s, plotY + 1 + 2 * s, w - 2 - 4 * s, 120 * s, s);
            totalH = panelH + 2 + plotH + 1;
        }

        s_bounds = new Vector4(x, y, w, totalH);
        if (Config.MoveMode)
        {
            s_opacity = 1;
            Outline(dl, x - 2, y - 2, w + 4, totalH + 4, Col(0xFFFFFF, 0x50 / 255f));
        }
    }

    static void DrawHeader(ImDrawListPtr dl, Frame frame, float x, float y, float w, float h, float s)
    {
        Icon(dl, "stopwatch", x + 5 * s, y + 5 * s, 18 * s, 18 * s);
        Run[] time = [new(FormatHms(frame.TimeElapsed), 13, s_regular, White100)];
        DrawRuns(dl, time, x + 28 * s, CenteredBaseline(time, y, h, s), s);

        if (frame.MaxDeaths > 0)
        {
            Run[] deaths = [new(frame.Deaths.ToString(Invariant) + "/" + frame.MaxDeaths.ToString(Invariant), 13, s_regular, White100)];
            float textX = x + w - 5 * s - MeasureRuns(deaths, s).X;
            DrawRuns(dl, deaths, textX, CenteredBaseline(deaths, y, h, s), s);
            Icon(dl, "skull", textX - 23 * s, y + 5 * s, 18 * s, 18 * s);
        }
    }

    static void DrawPlayer(ImDrawListPtr dl, FramePlayer row, StatusColumns columns, float x, float y, float w, float h, float s)
    {
        var (rgb, alpha) = PlayerColor(row);
        float rowOpacity = Config.HighlightSelf && !row.IsUser ? 0.5f : 1;

        Rect(dl, x, y, w, 1, Col(Gray));
        float top = y + 1, innerH = h - 1;

        float barW = w * (float)Math.Clamp(row.Percentage, 0, 100) / 100;
        if (barW >= 1)
        {
            float layer = alpha * 0.25f * rowOpacity;
            Gradient(dl, x, top, barW, innerH, Analogous(rgb), layer, true);
            Gradient(dl, x, top, barW, innerH, rgb, layer, false);
        }

        float savedOpacity = s_opacity;
        s_opacity *= rowOpacity;

        if (row.Weapon >= 0 && row.Weapon < WeaponIcons.Length)
            Icon(dl, WeaponIcons[row.Weapon], x + 2 * s, top + 8 * s, 26 * s, innerH - 16 * s);

        float right = x + w - 2 * s;
        Run[] dps = [new("DPS", 10, s_semibold, White400, 2), new(row.Dps.ToString("F1", Invariant), 12, s_medium, White50), new("/s", 9, s_regular, White400)];
        Run[] dmg = [new("DMG", 10, s_semibold, White400, 2), new(FormatN0(row.Damage), 12, s_medium, White50)];
        float dpsW = Config.ShowDps ? MeasureRuns(dps, s).X : 0;
        float dmgW = Config.ShowDamage ? MeasureRuns(dmg, s).X : 0;
        float half = innerH / 2;
        if (Config.ShowDps) DrawRuns(dl, dps, right - dpsW, CenteredBaseline(dps, top, half, s), s);
        if (Config.ShowDamage) DrawRuns(dl, dmg, right - dmgW, CenteredBaseline(dmg, top + half, half, s), s);

        double pct = Math.Max(0, row.Percentage);
        int decimals = Math.Max(0, (int)Math.Floor(pct % 1 * 100));
        Run[] pctRuns = [new(Math.Floor(pct).ToString("F0", Invariant), 13, s_medium, White), new("." + decimals.ToString("00", Invariant) + "%", 11, s_regular, White500)];
        float pctX = right - MathF.Max(dpsW, dmgW) - 2 * s - 5 * s - MeasureRuns(pctRuns, s).X;
        float arrowW = 7 * s, arrowH = 5 * s;
        float arrowX = pctX - 3 * s - arrowW;
        float pctBaseline = CenteredBaseline(pctRuns, top, innerH, s);
        DrawRuns(dl, pctRuns, pctX, pctBaseline, s);
        float digitCenter = pctBaseline - RunsAscent(pctRuns, s) * 0.36f;
        Triangle(dl, arrowX, digitCenter - arrowH / 2, arrowW, arrowH, row.IsIncreasing, Col(row.IsIncreasing ? Green : Red));

        DrawStatus(dl, row, columns, x + 30 * s, top, innerH, s);

        float nameX = x + 30 * s + columns.Width;
        float nameW = arrowX - nameX - 4 * s;
        float levelH = 0;
        if (Config.ShowHr)
        {
            Run[] level = [new("Lv.", 10, s_semibold, White400), new(" ", 10, s_regular, White50), new(row.HunterRank.ToString(Invariant), 10, s_regular, White50)];
            levelH = MeasureRuns(level, s).Y;
            DrawRuns(dl, level, nameX, MathF.Round(top + 5 * s + RunsAscent(level, s)), s);
        }
        string name = Trim(s_regular, 14 * s, row.Name, nameW);
        float nameH = Measure(s_regular, 14 * s, name != "" ? name : "A").Y;
        float areaTop = top + 5 * s + levelH;
        float areaH = innerH - 10 * s - levelH;
        float nameY = areaTop + (areaH - nameH) / 2;
        Text(dl, s_regular, 14 * s, nameX, nameY, Col(White50), name);
        // second pass slightly offset: a weight between Regular and Medium
        ImGui.PushFont(s_regular, FontSize(14 * s));
        dl.AddText(new Vector2(MathF.Round(nameX) + 0.4f * s, MathF.Round(nameY)), Col(White50), name);
        ImGui.PopFont();

        s_opacity = savedOpacity;
    }

    const float StatusSize = 11.5f, StatusMaxWidth = 28; // raw / element / affinity text

    readonly record struct StatusColumns(float StackW, float K0, float K1, float Width);

    static bool HasStatus(FramePlayer row) =>
        Config.ShowStatus && !row.IsNpc && (row.RawAttack != null || row.ElementalAttack != null || row.Affinity != null);

    static void StatusLines(FramePlayer row, List<(string Text, uint Rgb)> lines)
    {
        lines.Clear();
        if (row.RawAttack is not float raw) return;
        if (Config.ShowRawAttack) lines.Add((FormatCapped(raw), White));
        if (Config.ShowElementalAttack) lines.Add((FormatCapped(row.ElementalAttack ?? 0), Yellow));
    }

    static string AffinityText(FramePlayer row) =>
        row.Affinity is float a && Config.ShowAffinity ? a.ToString(Invariant) + "%" : null;

    static StatusColumns MeasureStatus(List<FramePlayer> rows, float innerH, float s)
    {
        float availH = innerH - 16 * s;
        float stackW = 0, stackH = 0, affinityW = 0, affinityH = 0;
        var lines = new List<(string Text, uint Rgb)>(2);
        foreach (var row in rows)
        {
            if (!HasStatus(row)) continue;
            StatusLines(row, lines);
            float rowH = 0;
            foreach (var line in lines)
            {
                var size = Measure(s_regular, StatusSize * s, line.Text);
                stackW = MathF.Max(stackW, size.X);
                rowH += size.Y;
            }
            stackH = MathF.Max(stackH, rowH);
            if (AffinityText(row) is string affinity)
            {
                var size = Measure(s_regular, StatusSize * s, affinity);
                affinityW = MathF.Max(affinityW, size.X);
                affinityH = MathF.Max(affinityH, size.Y);
            }
        }
        float k0 = stackW > 0 ? MathF.Min(1, MathF.Min(StatusMaxWidth * s / stackW, availH / stackH)) : 1;
        float k1 = affinityW > 0 ? MathF.Min(1, MathF.Min(StatusMaxWidth * s / affinityW, availH / affinityH)) : 1;
        float col0W = stackW > 0 ? stackW * k0 + 5 * s : 0;
        float content = col0W + affinityW * k1;
        return new StatusColumns(stackW, k0, k1, content > 0 ? content + 6 * s : 0);
    }

    static void DrawStatus(ImDrawListPtr dl, FramePlayer row, StatusColumns columns, float x, float top, float innerH, float s)
    {
        if (columns.Width <= 0 || !HasStatus(row)) return;
        float availH = innerH - 16 * s;
        float contentX = x + 3 * s, contentTop = top + 8 * s;

        var lines = new List<(string Text, uint Rgb)>(2);
        StatusLines(row, lines);
        if (lines.Count > 0)
        {
            float stackH = 0;
            foreach (var line in lines) stackH += Measure(s_regular, StatusSize * s, line.Text).Y * columns.K0;
            float ly = contentTop + (availH - stackH) / 2;
            foreach (var line in lines)
            {
                var size = Measure(s_regular, StatusSize * s, line.Text) * columns.K0;
                float lx = contentX + (columns.StackW * columns.K0 - size.X) / 2; // centered in the column
                Text(dl, s_regular, StatusSize * s * columns.K0, lx, ly, Col(line.Rgb), line.Text);
                ly += size.Y;
            }
        }
        if (AffinityText(row) is string affinity)
        {
            float col0W = columns.StackW > 0 ? columns.StackW * columns.K0 + 5 * s : 0;
            float h = Measure(s_regular, StatusSize * s, affinity).Y * columns.K1;
            Text(dl, s_regular, StatusSize * s * columns.K1, contentX + col0W, contentTop + (availH - h) / 2, Col(LightViolet300), affinity);
        }
    }

    static double NiceStep(double max, int lines)
    {
        double raw = max / lines;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (double factor in (ReadOnlySpan<double>)[1, 2, 2.5, 5, 10])
        {
            if (raw <= factor * magnitude) return factor * magnitude;
        }
        return 10 * magnitude;
    }

    static string FormatAxis(double value) => Config.PlotStrategy == "TotalDamage"
        ? Math.Round(value).ToString("F0", Invariant)
        : value.ToString("F2", Invariant) + "/s";

    static void DrawPlot(ImDrawListPtr dl, Frame frame, List<FramePlayer> rows, float x, float y, float w, float h, float s)
    {
        double maxY = Math.Max(5, frame.MaxPlotValue) * 1.15;
        double step = NiceStep(maxY, 4);
        float axisSize = 11 * s;

        float labelW = 0;
        for (double value = 0; value <= maxY; value += step) labelW = MathF.Max(labelW, Measure(s_regular, axisSize, FormatAxis(value)).X);
        float chartX = x + labelW + 6 * s;
        float chartW = w - (chartX - x) - 4 * s;
        float chartTop = y + 6 * s;
        float chartH = h - 12 * s;
        float chartBottom = chartTop + chartH;
        if (chartW < 10 || chartH < 10) return;

        for (double value = 0; value <= maxY; value += step)
        {
            float ly = MathF.Round(chartBottom - (float)(value / maxY) * chartH) + 0.5f;
            dl.AddLine(new Vector2(chartX, ly), new Vector2(chartX + chartW, ly), Col(Gray, 0.5f));
            string text = FormatAxis(value);
            var size = Measure(s_regular, axisSize, text);
            Text(dl, s_regular, axisSize, chartX - 4 * s - size.X, ly - size.Y / 2, Col(White500), text);
        }

        float minX = float.MaxValue, maxX = float.MinValue;
        foreach (var row in rows)
        {
            if (row.Plot.Length < 2) continue;
            minX = MathF.Min(minX, row.Plot[0]);
            maxX = MathF.Max(maxX, row.Plot[^2]);
        }
        if (maxX <= minX) return;
        float span = maxX - minX;

        var points = new List<Vector2>(256);
        foreach (var row in rows)
        {
            var plot = row.Plot;
            if (plot.Length < 4) continue;
            var (rgb, alpha) = PlayerColor(row);
            uint fill = Col(Analogous(rgb), alpha * 0.12f);
            uint stroke = Col(rgb, alpha);

            points.Clear();
            float lastX = float.MinValue;
            for (int i = 0; i + 1 < plot.Length; i += 2)
            {
                float sx = chartX + (plot[i] - minX) / span * chartW;
                if (sx - lastX < PlotStep * s && i != plot.Length - 2) continue;
                lastX = sx;
                points.Add(new Vector2(sx, chartBottom - (float)(Math.Min(plot[i + 1], maxY) / maxY) * chartH));
            }
            for (int i = 0; i + 1 < points.Count; i += FillEvery)
            {
                var p = points[i];
                var q = points[Math.Min(i + FillEvery, points.Count - 1)];
                dl.AddQuadFilled(p, q, new Vector2(q.X, chartBottom), new Vector2(p.X, chartBottom), fill);
            }
            for (int i = 1; i < points.Count; i++) dl.AddLine(points[i - 1], points[i], stroke, s);
        }
    }

    static void DrawNotice(ImDrawListPtr dl, string[] lines)
    {
        s_opacity = 1;
        float s = Config.Scale;
        float pad = 10 * s;
        float width = 0, height = pad;
        var sizes = new Vector2[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            sizes[i] = Measure(i == 0 ? s_semibold : s_regular, (i == 0 ? 13 : 12) * s, lines[i]);
            width = MathF.Max(width, sizes[i].X);
            height += sizes[i].Y + 3 * s;
        }
        width += pad * 2;
        height += pad - 3 * s;
        float x = Config.X, y = Config.Y, radius = 5 * s;
        Rect(dl, x, y, width, height, Col(Gray300, 0.9f), radius);
        Rect(dl, x, y + radius, 3 * s, height - radius * 2, Col(Red));
        Outline(dl, x, y, width, height, Col(Gray), radius);
        float ty = y + pad;
        for (int i = 0; i < lines.Length; i++)
        {
            Text(dl, i == 0 ? s_semibold : s_regular, (i == 0 ? 13 : 12) * s, x + pad, ty, Col(i == 0 ? Red : White100), lines[i]);
            ty += sizes[i].Y + 3 * s;
        }
    }

    public static ImFontPtr TitleFont => s_semibold;
    public static ImFontPtr BodyFont => s_regular;
    public static ImFontPtr MediumFont => s_medium;

    public static void WeaponIcon(ImDrawListPtr dl, int weapon, float x, float y, float size)
    {
        if (weapon >= 0 && weapon < WeaponIcons.Length) Icon(dl, WeaponIcons[weapon], x, y, size, size, 0xFFFFFFFF);
    }

    // config colors are ARGB, ImGui wants ABGR
    // the meter's graph fill, so the hunt history uses the same colors
    public static uint PlotFill(int colorIndex, float alpha)
    {
        uint argb = Config.Colors[Math.Clamp(colorIndex, 0, Config.Colors.Length - 1)];
        return ToImGui(Analogous(argb & 0xFFFFFF) | ((uint)Math.Clamp(alpha * (argb >> 24), 0, 255) << 24));
    }

    public static uint ToImGui(uint argb) =>
        (argb & 0xFF00FF00) | ((argb & 0xFF) << 16) | ((argb >> 16) & 0xFF);

    static void Icon(ImDrawListPtr dl, string name, float x, float y, float boxW, float boxH, uint tint = 0)
    {
        int bw = Math.Max(1, (int)MathF.Round(boxW)), bh = Math.Max(1, (int)MathF.Round(boxH));
        var icon = GetIcon(name, bw, bh);
        if (icon == null) return;
        var atlas = ImGui.GetIO().Fonts;
        var rect = new ImFontAtlasRect();
        if (!atlas.GetCustomRect(icon[0], ref rect)) return;
        float ix = MathF.Round(x + (bw - icon[1]) / 2f), iy = MathF.Round(y + (bh - icon[2]) / 2f);
        dl.AddImage(atlas.TexRef, new Vector2(ix, iy), new Vector2(ix + icon[1], iy + icon[2]), rect.Uv0, rect.Uv1, tint != 0 ? tint : Col(0xFFFFFF));
    }

    static int[] GetIcon(string name, int boxW, int boxH)
    {
        string key = name + "@" + boxW.ToString(Invariant) + "x" + boxH.ToString(Invariant);
        var atlas = ImGui.GetIO().Fonts;
        var probe = new ImFontAtlasRect();
        if (s_icons.TryGetValue(key, out var icon))
        {
            if (icon == null || atlas.GetCustomRect(icon[0], ref probe)) return icon;
            s_icons.Remove(key);
        }
        try
        {
            var (pixels, w, h) = Png.Load(Path.Combine(Plugin.ReframeworkDir, "images", "hunter_slice", name + ".png"));
            float f = Math.Min((float)boxW / w, (float)boxH / h);
            int tw = Math.Max(1, (int)MathF.Round(w * f)), th = Math.Max(1, (int)MathF.Round(h * f));
            int id = Upload(atlas, Png.Resize(pixels, w, h, tw, th), tw, th);
            icon = id >= 0 ? [id, tw, th] : null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Log.Once("icon:" + name, "icon " + name + ": " + e.Message);
            icon = null;
        }
        if (icon == null) IconErrors++;
        s_icons[key] = icon;
        return icon;
    }

    static int Upload(ImFontAtlasPtr atlas, uint[] pixels, int w, int h)
    {
        var rect = new ImFontAtlasRect();
        int id = atlas.AddCustomRect(w, h, ref rect);
        if (id < 0) return id;
        atlas.TexPixelsUseColors = true;
        var tex = atlas.TexData;
        ImGuiP.ImFontAtlasTextureBlockFill(tex, rect.X, rect.Y, w, h, 0);
        for (int row = 0; row < h; row++)
        {
            int start = 0;
            for (int col = 1; col <= w; col++)
            {
                if (col < w && pixels[row * w + col] == pixels[row * w + start]) continue;
                uint value = pixels[row * w + start];
                if (value >> 24 != 0) ImGuiP.ImFontAtlasTextureBlockFill(tex, rect.X + start, rect.Y + row, col - start, 1, value);
                start = col;
            }
        }
        ImGuiP.ImFontAtlasTextureBlockQueueUpload(atlas, tex, rect.X, rect.Y, w, h);
        return id;
    }
}

static class Png
{
    public static (uint[] Pixels, int Width, int Height) Load(string path)
    {
        var data = File.ReadAllBytes(path);
        int Int(int at) => (data[at] << 24) | (data[at + 1] << 16) | (data[at + 2] << 8) | data[at + 3];
        int width = 0, height = 0, channels = 0;
        using var idat = new MemoryStream();
        for (int at = 8; at + 8 <= data.Length;)
        {
            int length = Int(at);
            string type = System.Text.Encoding.ASCII.GetString(data, at + 4, 4);
            if (type == "IHDR")
            {
                width = Int(at + 8);
                height = Int(at + 12);
                byte depth = data[at + 16], color = data[at + 17], interlace = data[at + 20];
                if (depth != 8 || interlace != 0 || (color != 2 && color != 6)) throw new InvalidDataException("unsupported PNG format");
                channels = color == 6 ? 4 : 3;
            }
            else if (type == "IDAT") idat.Write(data, at + 8, length);
            else if (type == "IEND") break;
            at += 12 + length;
        }
        if (channels == 0) throw new InvalidDataException("no PNG header");

        idat.Position = 0;
        using var inflated = new MemoryStream();
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress)) zlib.CopyTo(inflated);
        var raw = inflated.GetBuffer();
        int stride = width * channels;
        if (inflated.Length < (long)(stride + 1) * height) throw new InvalidDataException("truncated PNG");
        var current = new byte[stride];
        var previous = new byte[stride];
        var pixels = new uint[width * height];
        for (int y = 0; y < height; y++)
        {
            int offset = y * (stride + 1);
            byte filter = raw[offset];
            for (int i = 0; i < stride; i++)
            {
                int a = i >= channels ? current[i - channels] : 0;
                int b = previous[i];
                int c = i >= channels ? previous[i - channels] : 0;
                current[i] = (byte)(raw[offset + 1 + i] + filter switch
                {
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => 0,
                });
            }
            for (int x = 0; x < width; x++)
            {
                int i = x * channels;
                uint alpha = channels == 4 ? current[i + 3] : 255u;
                pixels[y * width + x] = (alpha << 24) | ((uint)current[i + 2] << 16) | ((uint)current[i + 1] << 8) | current[i];
            }
            (current, previous) = (previous, current);
        }
        return (pixels, width, height);
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    public static uint[] Resize(uint[] source, int w, int h, int tw, int th)
    {
        var result = new uint[tw * th];
        double fx = (double)w / tw, fy = (double)h / th;
        for (int ty = 0; ty < th; ty++)
        {
            double y0 = ty * fy, y1 = y0 + fy;
            for (int tx = 0; tx < tw; tx++)
            {
                double x0 = tx * fx, x1 = x0 + fx;
                double r = 0, g = 0, b = 0, a = 0, area = 0;
                for (int sy = (int)y0; sy < Math.Min(h, (int)Math.Ceiling(y1)); sy++)
                {
                    double wy = Math.Min(y1, sy + 1) - Math.Max(y0, sy);
                    for (int sx = (int)x0; sx < Math.Min(w, (int)Math.Ceiling(x1)); sx++)
                    {
                        double weight = wy * (Math.Min(x1, sx + 1) - Math.Max(x0, sx));
                        uint p = source[sy * w + sx];
                        double pa = (p >> 24) / 255.0 * weight;
                        r += (p & 0xFF) * pa;
                        g += ((p >> 8) & 0xFF) * pa;
                        b += ((p >> 16) & 0xFF) * pa;
                        a += pa;
                        area += weight;
                    }
                }
                if (a <= 0) continue;
                uint Channel(double v) => (uint)Math.Clamp(Math.Round(v / a), 0, 255);
                uint alpha = (uint)Math.Clamp(Math.Round(a / area * 255), 0, 255);
                result[ty * tw + tx] = (alpha << 24) | (Channel(b) << 16) | (Channel(g) << 8) | Channel(r);
            }
        }
        return result;
    }
}

static class Cursor
{
    [StructLayout(LayoutKind.Sequential)]
    struct Point
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    static extern bool ScreenToClient(IntPtr window, ref Point point);

    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int index);

    const int VK_LBUTTON = 0x01, VK_RBUTTON = 0x02, SM_SWAPBUTTON = 23;
    static readonly uint s_processId = (uint)Environment.ProcessId;
    static bool s_failed;

    public static bool TryGet(out Vector2 position, out bool leftDown)
    {
        position = default;
        leftDown = false;
        if (s_failed) return false;
        try
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero) return false;
            _ = GetWindowThreadProcessId(window, out uint processId);
            if (processId != s_processId) return true;
            if (!GetCursorPos(out Point point) || !ScreenToClient(window, ref point)) return false;
            if (!GetClientRect(window, out Rect client) || client.Right <= 0 || client.Bottom <= 0) return false;
            var display = ImGui.GetIO().DisplaySize;
            position = new Vector2(point.X * display.X / client.Right, point.Y * display.Y / client.Bottom);
            int button = GetSystemMetrics(SM_SWAPBUTTON) != 0 ? VK_RBUTTON : VK_LBUTTON;
            leftDown = (GetAsyncKeyState(button) & 0x8000) != 0;
            return true;
        }
        catch (Exception)
        {
            s_failed = true;
            return false;
        }
    }
}

static class Preview
{
    const int Seconds = 600, SampleSeconds = 10;
    static Frame s_frame;
    static string s_strategy;

    public static Frame Get()
    {
        if (s_frame != null && s_strategy == Config.PlotStrategy) return s_frame;
        s_strategy = Config.PlotStrategy;
        s_frame = Build(s_strategy);
        return s_frame;
    }

    static Frame Build(string strategy)
    {
        (string Name, int Weapon, int Color, double Dps, float Raw, double Element, float Affinity)[] hunters =
        [
            ("You", 3, 0, 142, 1180, 420, 35),
            ("Hunter 2", 0, 2, 118, 1320, 0, 20),
            ("Hunter 3", 10, 3, 96, 980, 380, 45),
            ("Hunter 4", 11, 4, 71, 860, 510, 30),
        ];
        double total = 0;
        foreach (var hunter in hunters) total += hunter.Dps;

        var random = new Random(7);
        var players = new FramePlayer[hunters.Length];
        double maxPlot = 0;
        for (int i = 0; i < hunters.Length; i++)
        {
            var hunter = hunters[i];
            var plot = new float[(Seconds / SampleSeconds + 1) * 2];
            double damage = 0, average = 0;
            for (int point = 0, t = 0; t <= Seconds; t += SampleSeconds, point++)
            {
                double dps = Math.Max(0, hunter.Dps * (1 + 0.45 * Math.Sin(t / 37.0 + i) + 0.25 * (random.NextDouble() - 0.5)));
                damage += dps * SampleSeconds;
                average = point == 0 ? dps : average * 0.8 + dps * 0.2;
                double value = strategy switch
                {
                    "TotalDamage" => damage,
                    "MovingAverageDamagePerSecond" => average,
                    _ => t == 0 ? 0 : damage / t,
                };
                plot[point * 2] = t;
                plot[point * 2 + 1] = (float)value;
                maxPlot = Math.Max(maxPlot, value);
            }
            players[i] = new FramePlayer
            {
                Name = hunter.Name,
                Damage = (int)(hunter.Dps * Seconds),
                Dps = hunter.Dps,
                Percentage = hunter.Dps / total * 100,
                IsIncreasing = i % 2 == 0,
                Weapon = hunter.Weapon,
                HunterRank = 999 - i * 137,
                IsUser = i == 0,
                ColorIndex = hunter.Color,
                RawAttack = hunter.Raw,
                ElementalAttack = hunter.Element > 0 ? hunter.Element : null,
                Affinity = hunter.Affinity,
                Plot = plot,
            };
        }
        return new Frame
        {
            Sequence = -1,
            Status = "ok",
            InHuntingZone = true,
            InQuest = true,
            TimeElapsed = Seconds,
            Deaths = 1,
            MaxDeaths = 3,
            MaxPlotValue = maxPlot,
            Players = players,
        };
    }
}
