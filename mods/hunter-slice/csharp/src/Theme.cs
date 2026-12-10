using System;
using System.Collections.Generic;
using System.Numerics;
using Hexa.NET.ImGui;

namespace HunterSlice;

// palette, style and custom drawn controls shared by the settings and the history window
static class Theme
{
    // ImGui colors are 0xAABBGGRR
    public const uint Background = 0xF71C1715, Panel = 0xFF201B19, Surface = 0xFF28211E, SurfaceHover = 0xFF332A26, SurfaceActive = 0xFF3D322D;
    public const uint Rule = 0xFF3A302C, TextColor = 0xFFF0EAE8, Accent = 0xFF41A5F2, AccentDim = 0x3341A5F2;
    public const uint Hint = 0xFFA3928B, Green = 0xFF8AC34C, Red = 0xFF4B53E5, Yellow = 0xFF4AB0E8, Gray = 0xFF8B8079;

    static readonly (ImGuiCol Col, uint Value)[] Colors =
    [
        (ImGuiCol.WindowBg, Background), (ImGuiCol.ChildBg, 0), (ImGuiCol.PopupBg, 0xFA211B18),
        (ImGuiCol.Border, Rule), (ImGuiCol.Separator, Rule), (ImGuiCol.Text, TextColor), (ImGuiCol.TextDisabled, Hint),
        (ImGuiCol.TitleBg, 0xFF161210), (ImGuiCol.TitleBgActive, 0xFF1A1613), (ImGuiCol.TitleBgCollapsed, 0xFF161210),
        (ImGuiCol.FrameBg, Surface), (ImGuiCol.FrameBgHovered, SurfaceHover), (ImGuiCol.FrameBgActive, SurfaceActive),
        (ImGuiCol.Button, Surface), (ImGuiCol.ButtonHovered, SurfaceHover), (ImGuiCol.ButtonActive, SurfaceActive),
        (ImGuiCol.Header, Surface), (ImGuiCol.HeaderHovered, SurfaceHover), (ImGuiCol.HeaderActive, SurfaceActive),
        (ImGuiCol.CheckMark, Accent), (ImGuiCol.SliderGrab, Accent), (ImGuiCol.SliderGrabActive, 0xFF5CB8F5),
        (ImGuiCol.TableHeaderBg, 0), (ImGuiCol.TableBorderLight, Rule), (ImGuiCol.TableBorderStrong, Rule),
        (ImGuiCol.TableRowBg, 0), (ImGuiCol.TableRowBgAlt, 0x08FFFFFF),
        (ImGuiCol.ScrollbarBg, 0), (ImGuiCol.ScrollbarGrab, SurfaceActive), (ImGuiCol.ScrollbarGrabHovered, 0xFF4A3D37),
        (ImGuiCol.ScrollbarGrabActive, 0xFF574840), (ImGuiCol.ResizeGrip, 0), (ImGuiCol.ResizeGripHovered, AccentDim),
        (ImGuiCol.ResizeGripActive, Accent), (ImGuiCol.TextSelectedBg, 0x5541A5F2), (ImGuiCol.NavCursor, Accent),
    ];

    static readonly (ImGuiStyleVar Var, Vector2 Value)[] Sizes =
    [
        (ImGuiStyleVar.WindowPadding, new(16, 14)), (ImGuiStyleVar.FramePadding, new(10, 5)), (ImGuiStyleVar.ItemSpacing, new(10, 8)),
        (ImGuiStyleVar.CellPadding, new(8, 5)),
    ];

    static readonly (ImGuiStyleVar Var, float Value)[] Scalars =
    [
        (ImGuiStyleVar.WindowRounding, 10), (ImGuiStyleVar.ChildRounding, 8), (ImGuiStyleVar.FrameRounding, 6),
        (ImGuiStyleVar.PopupRounding, 8), (ImGuiStyleVar.ScrollbarSize, 10), (ImGuiStyleVar.ScrollbarRounding, 8),
        (ImGuiStyleVar.GrabRounding, 4), (ImGuiStyleVar.GrabMinSize, 12),
        (ImGuiStyleVar.WindowBorderSize, 1), (ImGuiStyleVar.ChildBorderSize, 0), (ImGuiStyleVar.FrameBorderSize, 0),
    ];

    static readonly Stack<bool> s_fonts = new();

    public static void Push()
    {
        foreach (var (col, value) in Colors) ImGui.PushStyleColor(col, value);
        foreach (var (var, value) in Sizes) ImGui.PushStyleVar(var, value);
        foreach (var (var, value) in Scalars) ImGui.PushStyleVar(var, value);
        var font = Overlay.BodyFont;
        s_fonts.Push(!font.IsNull);
        if (!font.IsNull) ImGui.PushFont(font, 15);
    }

    public static void Pop()
    {
        if (s_fonts.Pop()) ImGui.PopFont();
        ImGui.PopStyleVar(Sizes.Length + Scalars.Length);
        ImGui.PopStyleColor(Colors.Length);
    }

    // applies the style alpha, so custom drawn controls fade with BeginDisabled and dimmed sections
    public static uint C(uint color) => ImGui.GetColorU32(color);

    public static uint Mix(uint a, uint b, float t)
    {
        uint result = 0;
        for (int shift = 0; shift < 32; shift += 8)
        {
            float ca = (a >> shift) & 0xFF, cb = (b >> shift) & 0xFF;
            result |= (uint)Math.Clamp(ca + (cb - ca) * t, 0, 255) << shift;
        }
        return result;
    }

    public static uint Alpha(uint color, uint alpha) => (color & 0x00FFFFFF) | (Math.Min(alpha, 255) << 24);

    static readonly Dictionary<uint, float> s_fade = [];

    // eases towards 1 while on and back to 0, for hover highlights and switches
    public static float Fade(uint id, bool on)
    {
        float value = s_fade.GetValueOrDefault(id, on ? 1 : 0);
        float step = Math.Min(1, ImGui.GetIO().DeltaTime * 14);
        value += ((on ? 1 : 0) - value) * step;
        s_fade[id] = value;
        return value;
    }

    public static void WithFont(ImFontPtr font, float size, Action draw)
    {
        if (font.IsNull)
        {
            draw();
            return;
        }
        ImGui.PushFont(font, size);
        draw();
        ImGui.PopFont();
    }

    public static void Draw(ImDrawListPtr dl, ImFontPtr font, float size, Vector2 pos, uint color, string text, float maxWidth = 0) =>
        WithFont(font, size, () => dl.AddText(pos, C(color), maxWidth > 0 ? Fit(text, maxWidth) : text));

    public static Vector2 Measure(ImFontPtr font, float size, string text)
    {
        var result = Vector2.Zero;
        WithFont(font, size, () => result = ImGui.CalcTextSize(text));
        return result;
    }

    public static string Fit(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width) return text;
        int length = text.Length;
        while (length > 1 && ImGui.CalcTextSize(text[..length] + "...").X > width) length--;
        return text[..length].TrimEnd() + "...";
    }

    // small uppercase heading with a rule running to the right edge
    public static void Section(string title)
    {
        ImGui.Dummy(new Vector2(0, 4));
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        float width = ImGui.GetContentRegionAvail().X;
        string text = title.ToUpperInvariant();
        var size = Measure(Overlay.MediumFont, 12, text);
        Draw(dl, Overlay.MediumFont, 12, pos, Hint, text);
        float y = pos.Y + size.Y / 2 + 1;
        dl.AddLine(new Vector2(pos.X + size.X + 10, y), new Vector2(pos.X + width, y), C(Rule));
        ImGui.Dummy(new Vector2(width, size.Y + 2));
    }

    public static bool Switch(string id, ref bool value)
    {
        float frame = ImGui.GetFrameHeight(), h = frame - 8, w = h * 1.8f;
        var pos = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.InvisibleButton(id, new Vector2(w, frame));
        if (clicked) value = !value;
        uint itemId = ImGui.GetItemID();
        float hover = Fade(itemId ^ 0x5A5A5A5A, ImGui.IsItemHovered());
        float t = Fade(itemId, value);
        var dl = ImGui.GetWindowDrawList();
        var min = pos + new Vector2(0, 4);
        uint track = Mix(Mix(SurfaceActive, 0xFF4A3D37, hover), Accent, t);
        dl.AddRectFilled(min, min + new Vector2(w, h), C(track), h / 2);
        float radius = h / 2 - 3;
        float x = min.X + h / 2 + (w - h) * t;
        dl.AddCircleFilled(new Vector2(x, min.Y + h / 2), radius, C(Mix(0xFFC8BDB8, 0xFFFFFFFF, t)));
        return clicked;
    }

    public static float ChipWidth(string label) => ImGui.CalcTextSize(label).X + 32;

    public static bool Chip(string id, string label, bool on)
    {
        float frame = ImGui.GetFrameHeight();
        var size = new Vector2(ChipWidth(label), frame);
        var pos = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.InvisibleButton(id, size);
        float hover = Fade(ImGui.GetItemID(), ImGui.IsItemHovered());
        var dl = ImGui.GetWindowDrawList();
        var dot = pos + new Vector2(15, frame / 2);
        if (on)
        {
            dl.AddRectFilled(pos, pos + size, C(Alpha(Accent, (uint)(0x2A + 0x18 * hover))), frame / 2);
            dl.AddRect(pos, pos + size, C(Alpha(Accent, 0x90)), frame / 2);
            dl.AddCircleFilled(dot, 3.5f, C(Accent));
        }
        else
        {
            dl.AddRectFilled(pos, pos + size, C(Mix(Surface, SurfaceHover, hover)), frame / 2);
            dl.AddCircle(dot, 3.5f, C(Hint), 0, 1.2f);
        }
        dl.AddText(new Vector2(pos.X + 24, pos.Y + (frame - ImGui.GetTextLineHeight()) / 2), C(on ? Accent : Mix(Hint, TextColor, hover)), label);
        return clicked;
    }

    public static float ButtonWidth(string label) => ImGui.CalcTextSize(label).X + 24;

    public static bool Button(string id, string label, bool primary = false)
    {
        var size = new Vector2(ButtonWidth(label), ImGui.GetFrameHeight());
        var pos = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.InvisibleButton(id, size);
        float hover = Fade(ImGui.GetItemID(), ImGui.IsItemHovered());
        bool held = ImGui.IsItemActive();
        var dl = ImGui.GetWindowDrawList();
        uint bg = primary ? Alpha(Accent, (uint)(0x30 + 0x20 * hover + (held ? 0x20 : 0))) : Mix(Surface, held ? SurfaceActive : SurfaceHover, hover);
        dl.AddRectFilled(pos, pos + size, C(bg), 6);
        uint text = primary ? Accent : Mix(0xFFD8D0CC, TextColor, hover);
        dl.AddText(pos + new Vector2(12, (size.Y - ImGui.GetTextLineHeight()) / 2), C(text), label);
        return clicked;
    }

    public const float ResetWidth = 20;

    // circular arrow, only drawn while the value differs from its default
    public static bool ResetIcon(string id, bool visible)
    {
        var size = new Vector2(ResetWidth, ImGui.GetFrameHeight());
        if (!visible)
        {
            ImGui.Dummy(size);
            return false;
        }
        var pos = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.InvisibleButton(id, size);
        float hover = Fade(ImGui.GetItemID(), ImGui.IsItemHovered());
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Reset to default");
        var dl = ImGui.GetWindowDrawList();
        var center = pos + size / 2;
        uint color = C(Mix(Hint, Accent, hover));
        const float radius = 5.5f;
        dl.PathArcTo(center, radius, -MathF.PI * 0.35f, MathF.PI * 1.35f, 16);
        dl.PathStroke(color, ImDrawFlags.None, 1.6f);
        var tip = center + new Vector2(MathF.Cos(-MathF.PI * 0.35f), MathF.Sin(-MathF.PI * 0.35f)) * radius;
        dl.AddTriangleFilled(tip + new Vector2(-3.5f, -3), tip + new Vector2(2.5f, -1.5f), tip + new Vector2(-1, 3), color);
        return clicked;
    }

    // tinted box with a stripe on the left, the text wraps inside
    public static void Banner(string text, uint color)
    {
        var dl = ImGui.GetWindowDrawList();
        float width = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();
        float height = ImGui.CalcTextSize(text, false, width - 26).Y + 14;
        dl.AddRectFilled(pos, pos + new Vector2(width, height), C(Alpha(color, 0x24)), 6);
        dl.AddRectFilled(pos, pos + new Vector2(3, height), C(color), 6, ImDrawFlags.RoundCornersLeft);
        ImGui.SetCursorScreenPos(pos + new Vector2(14, 7));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - 26);
        ImGui.PushStyleColor(ImGuiCol.Text, Mix(color, TextColor, 0.35f));
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();
        ImGui.SetCursorScreenPos(pos);
        ImGui.Dummy(new Vector2(width, height));
    }

    public static int Tabs(string id, string[] labels, int index)
    {
        var dl = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        float width = ImGui.GetContentRegionAvail().X, line = ImGui.GetTextLineHeight(), height = line + 14;
        float x = start.X;
        for (int i = 0; i < labels.Length; i++)
        {
            float w = ImGui.CalcTextSize(labels[i]).X + 20;
            ImGui.SetCursorScreenPos(new Vector2(x, start.Y));
            if (ImGui.InvisibleButton(id + i, new Vector2(w, height))) index = i;
            float hover = Fade(ImGui.GetID(id + i), ImGui.IsItemHovered() || i == index);
            dl.AddText(new Vector2(x + 10, start.Y + 5), C(Mix(Hint, TextColor, hover)), labels[i]);
            if (i == index) dl.AddRectFilled(new Vector2(x + 6, start.Y + height - 3), new Vector2(x + w - 6, start.Y + height - 1), C(Accent), 1);
            x += w;
        }
        dl.AddLine(new Vector2(start.X, start.Y + height - 1), new Vector2(start.X + width, start.Y + height - 1), C(Rule));
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, height + 4));
        return index;
    }

    public static float SegmentedWidth(string[] labels)
    {
        float width = 4;
        foreach (string label in labels) width += ImGui.CalcTextSize(label).X + 20;
        return width;
    }

    public static int Segmented(string id, string[] labels, int index)
    {
        var dl = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        float height = ImGui.GetFrameHeight();
        dl.AddRectFilled(start, start + new Vector2(SegmentedWidth(labels), height), C(Surface), height / 2);
        float x = start.X + 2;
        for (int i = 0; i < labels.Length; i++)
        {
            float w = ImGui.CalcTextSize(labels[i]).X + 20;
            ImGui.SetCursorScreenPos(new Vector2(x, start.Y));
            if (ImGui.InvisibleButton(id + i, new Vector2(w, height))) index = i;
            bool active = i == index;
            float hover = Fade(ImGui.GetID(id + i), ImGui.IsItemHovered());
            var min = new Vector2(x, start.Y + 2);
            var max = new Vector2(x + w, start.Y + height - 2);
            if (active) dl.AddRectFilled(min, max, C(AccentDim), (height - 4) / 2);
            else if (hover > 0.01f) dl.AddRectFilled(min, max, C(Alpha(SurfaceActive, (uint)(255 * hover))), (height - 4) / 2);
            uint color = active ? Accent : Mix(Hint, TextColor, hover);
            dl.AddText(new Vector2(x + 10, start.Y + (height - ImGui.GetTextLineHeight()) / 2), C(color), labels[i]);
            x += w;
        }
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(SegmentedWidth(labels), height));
        return index;
    }

    public static float Pill(ImDrawListPtr dl, Vector2 pos, string text, uint color)
    {
        var size = ImGui.CalcTextSize(text);
        var max = pos + size + new Vector2(14, 4);
        dl.AddRectFilled(pos, max, C(Alpha(color, 0x30)), size.Y);
        dl.AddText(pos + new Vector2(7, 2), C(color), text);
        return max.X - pos.X;
    }

    public static void Sparkline(ImDrawListPtr dl, Vector2 min, Vector2 size, float[] values, uint color)
    {
        if (values == null || values.Length < 2) return;
        float top = 1;
        foreach (float v in values) top = Math.Max(top, v);
        var points = new Vector2[values.Length];
        for (int i = 0; i < values.Length; i++)
            points[i] = new Vector2(min.X + size.X * i / (values.Length - 1), min.Y + size.Y - size.Y * values[i] / top);
        for (int i = 1; i < points.Length; i++)
        {
            dl.AddQuadFilled(points[i - 1], points[i], new Vector2(points[i].X, min.Y + size.Y), new Vector2(points[i - 1].X, min.Y + size.Y), C(Alpha(color, 0x26)));
            dl.AddLine(points[i - 1], points[i], C(color), 1.5f);
        }
    }
}
