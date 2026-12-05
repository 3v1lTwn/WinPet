using System.Runtime.InteropServices;
using Microsoft.Win32;
using WinPet.Core;

namespace WinPet;

/// <summary>
/// Win32 P/Invoke helpers for front-to-back visible window detection (with occlusion filtering),
/// click-through overlay style, cursor polling, and Windows Launch at Startup.
/// </summary>
public static class Win32WindowDetector
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int DWMWA_CLOAKED = 14;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    public static POINT GetCursorScreenPosition()
    {
        GetCursorPos(out var pt);
        return pt;
    }

    public static void ConfigureOverlayWindow(IntPtr hwnd, bool clickThrough)
    {
        if (hwnd == IntPtr.Zero) return;
        var style = GetWindowLong(hwnd, GWL_EXSTYLE);
        style |= WS_EX_TOOLWINDOW;
        if (clickThrough)
            style |= WS_EX_TRANSPARENT;
        else
            style &= ~WS_EX_TRANSPARENT;
        SetWindowLong(hwnd, GWL_EXSTYLE, style);
    }

    /// <summary>
    /// Returns visible, unoccluded window rectangles in bottom-left Y-up DIPs relative to the given screen work area.
    /// </summary>
    public static List<Rect2D> VisibleWindowPerches(
        System.Drawing.Rectangle workAreaPixels,
        double dpiScaleX,
        double dpiScaleY)
    {
        var myPid = (uint)Environment.ProcessId;
        var scaleX = Math.Max(0.5, dpiScaleX);
        var scaleY = Math.Max(0.5, dpiScaleY);
        var workDipW = workAreaPixels.Width / scaleX;
        var workDipH = workAreaPixels.Height / scaleY;

        var occluders = new List<Rect2D>();
        var results = new List<Rect2D>();

        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;

            GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == myPid) return true;

            if (DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            {
                return true;
            }

            RECT r;
            if (DwmGetWindowAttribute(hWnd, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf<RECT>()) != 0)
            {
                if (!GetWindowRect(hWnd, out r)) return true;
            }

            var wPx = r.Right - r.Left;
            var hPx = r.Bottom - r.Top;
            if (wPx < 140 || hPx < 100) return true;

            // Convert physical screen pixels to monitor-local bottom-left Y-up DIPs
            var leftDip = (r.Left - workAreaPixels.Left) / scaleX;
            var rightDip = (r.Right - workAreaPixels.Left) / scaleX;
            var topYDip = (workAreaPixels.Bottom - r.Top) / scaleY;
            var bottomYDip = (workAreaPixels.Bottom - r.Bottom) / scaleY;

            // Clip horizontally to this monitor
            var clampedLeft = Math.Max(0, leftDip);
            var clampedRight = Math.Min(workDipW, rightDip);
            var clampedW = clampedRight - clampedLeft;
            if (clampedW < 100) return true;

            var rect = new Rect2D(clampedLeft, Math.Max(0, bottomYDip), clampedW, Math.Max(0, topYDip - Math.Max(0, bottomYDip)));

            // Ignore fullscreen / maximized background shells that cover almost the entire monitor
            var isFullscreen = rect.Width >= workDipW * 0.96 && rect.Height >= workDipH * 0.94;
            if (!isFullscreen && topYDip > 20 && topYDip < workDipH - 32)
            {
                // Front-to-back top-edge occlusion test (same as MacPet!)
                var sampleCount = 5;
                var visibleSamples = 0;
                var checkY = topYDip - 6;
                for (var i = 0; i < sampleCount; i++)
                {
                    var frac = (i + 0.5) / sampleCount;
                    var sx = rect.MinX + rect.Width * frac;
                    var covered = false;
                    foreach (var occ in occluders)
                    {
                        if (sx >= occ.MinX && sx <= occ.MaxX && checkY >= occ.MinY && checkY <= occ.MaxY)
                        {
                            covered = true;
                            break;
                        }
                    }
                    if (!covered) visibleSamples++;
                }

                if (visibleSamples >= 2)
                {
                    results.Add(rect);
                }
            }

            // Record this window as an occluder for windows behind it
            occluders.Add(new Rect2D(leftDip, bottomYDip, rightDip - leftDip, topYDip - bottomYDip));
            return true;
        }, IntPtr.Zero);

        return results;
    }

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "WinPet";

    public static bool IsLaunchAtLoginEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(AppValueName) is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch
        {
            return false;
        }
    }

    public static void SetLaunchAtLogin(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            if (key is null) return;
            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(AppValueName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(AppValueName, false);
            }
        }
        catch
        {
            // Ignore registry permission errors
        }
    }
}
