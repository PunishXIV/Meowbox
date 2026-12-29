using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace meowbox.Native;

public static class GameWindow
{
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    private static readonly TimeSpan SettledAfter = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(30);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowExW(IntPtr hWndParent, IntPtr hWndChildAfter, string lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    // Null if the game exits before showing its window.
    public static IntPtr? WaitForWindow(uint gamePid)
    {
        using var game = Process.GetProcessById((int)gamePid);
        while(!game.HasExited)
        {
            if(FindVisibleWindow(gamePid) is { } window) return window;
            Thread.Sleep(250);
        }
        return null;
    }

    // The game resizes its own window while starting up, so the placement is repeated until it sticks.
    public static void Place(IntPtr window, int x, int y, int width, int height)
    {
        var placed = new RECT();
        var placedAt = DateTime.UtcNow;
        var deadline = placedAt + GiveUpAfter;

        while(DateTime.UtcNow < deadline && DateTime.UtcNow - placedAt < SettledAfter)
        {
            if(!GetWindowRect(window, out var current)) return;

            if(current != placed)
            {
                if(!SetWindowPos(window, IntPtr.Zero, x, y, width, height, SWP_NOZORDER | SWP_NOACTIVATE)) throw new Win32Exception(Marshal.GetLastWin32Error());

                // The game may clamp the size, so compare against what it accepted.
                GetWindowRect(window, out placed);
                placedAt = DateTime.UtcNow;
            }

            Thread.Sleep(250);
        }
    }

    private static IntPtr? FindVisibleWindow(uint gamePid)
    {
        var window = IntPtr.Zero;
        while((window = FindWindowExW(IntPtr.Zero, window, "FFXIVGAME", null)) != IntPtr.Zero)
        {
            GetWindowThreadProcessId(window, out var pid);
            if(pid == gamePid && IsWindowVisible(window)) return window;
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct RECT(int Left, int Top, int Right, int Bottom);
}
