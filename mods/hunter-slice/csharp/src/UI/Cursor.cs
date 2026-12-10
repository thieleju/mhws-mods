using Hexa.NET.ImGui;
using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace HunterSlice;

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
