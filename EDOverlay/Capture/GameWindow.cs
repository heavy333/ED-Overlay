using System.Runtime.InteropServices;

namespace EDOverlay.Capture;

[StructLayout(LayoutKind.Sequential)]
internal struct PixelBounds : IEquatable<PixelBounds>
{
    internal int Left, Top, Right, Bottom;
    internal readonly int Width => Right - Left;
    internal readonly int Height => Bottom - Top;
    public readonly bool Equals(PixelBounds r) => Left == r.Left && Top == r.Top && Right == r.Right && Bottom == r.Bottom;
    public override readonly bool Equals(object? obj) => obj is PixelBounds r && Equals(r);
    public override readonly int GetHashCode() => HashCode.Combine(Left, Top, Right, Bottom);
}

internal static class GameWindow
{
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out PixelBounds bounds);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out PixelBounds bounds, int size);

    internal static nint ForegroundGame()
    {
        nint hwnd = GetForegroundWindow();
        if (hwnd == 0 || IsIconic(hwnd) || !IsWindowVisible(hwnd)) return 0;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return 0;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return string.Equals(process.ProcessName, "EliteDangerous64", StringComparison.OrdinalIgnoreCase) ? hwnd : 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        { return 0; }
    }

    internal static PixelBounds Bounds(nint hwnd)
    {
        if (hwnd == 0 || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return default;
        if (DwmGetWindowAttribute(hwnd, 9, out var rect, 16) != 0 && !GetWindowRect(hwnd, out rect)) return default;
        return rect;
    }
}
