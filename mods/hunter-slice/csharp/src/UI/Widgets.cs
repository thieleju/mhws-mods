using System;
using System.Numerics;
using Hexa.NET.ImGui;
using static HunterSlice.Theme;

namespace HunterSlice;

// custom drawn controls in the theme's style
static class Widgets
{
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
