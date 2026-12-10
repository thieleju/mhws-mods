using System;
using System.Collections.Generic;
using System.Numerics;
using Hexa.NET.ImGui;

namespace HunterSlice;

// palette, style and drawing helpers shared by the settings and the history window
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
}
