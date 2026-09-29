using System.Runtime.InteropServices;

namespace FoldDesktop.Core;

/// <summary>窗口位置用物理像素读写，绕开 WPF DIP 换算的不确定性。</summary>
public static class NativeMethods
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
    private static extern bool IsWindowVisibleNative(IntPtr hWnd);

    /// <summary>窗口当前是否可见（未隐藏、未最小化）。</summary>
    public static bool IsWindowVisible(IntPtr hwnd) => IsWindowVisibleNative(hwnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X, Y;
    }

    public const int SW_HIDE = 0;
    public const int SW_SHOWNOACTIVATE = 4;
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const long WS_EX_TOPMOST = 0x00000008;

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    public static (double X, double Y, double W, double H) GetWindowRectPhysical(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out RECT r))
            return (0, 0, 0, 0);
        return (r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    /// <summary>按物理像素移动窗口（保持 z 序与尺寸）。</summary>
    public static void SetWindowPosPx(IntPtr hwnd, double x, double y)
    {
        SetWindowPos(hwnd, IntPtr.Zero, (int)Math.Round(x), (int)Math.Round(y), 0, 0,
            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>按物理像素设置窗口尺寸（保持位置与 z 序）。</summary>
    public static void SetWindowSizePx(IntPtr hwnd, double w, double h)
    {
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, (int)Math.Round(w), (int)Math.Round(h),
            SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);

    /// <summary>置顶/取消置顶（不改位置尺寸、不激活）。</summary>
    public static void SetWindowTopmost(IntPtr hwnd, bool topmost)
    {
        SetWindowPos(hwnd, topmost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>当前是否 TOPMOST 窗口。</summary>
    public static bool IsTopmost(IntPtr hwnd) =>
        (GetWindowLongEx(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOPMOST) != 0;

    public static void HideForCapture(IntPtr hwnd) => ShowWindow(hwnd, SW_HIDE);

    public static void ShowAfterCapture(IntPtr hwnd) => ShowWindow(hwnd, SW_SHOWNOACTIVATE);

    /// <summary>等待 DWM 合成完当前帧：隐藏窗口后必须等到下一帧，截屏才不含自身。</summary>
    public static void FlushComposition() => DwmFlush();

    public static IntPtr GetWindowLongEx(IntPtr hwnd, int index) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, index) : new IntPtr(GetWindowLong32(hwnd, index));

    public static void SetWindowLongEx(IntPtr hwnd, int index, IntPtr value)
    {
        if (IntPtr.Size == 8) SetWindowLongPtr64(hwnd, index, value);
        else SetWindowLong32(hwnd, index, value.ToInt32());
    }

    public static POINT ScreenToClientPx(IntPtr hwnd, int screenX, int screenY)
    {
        var p = new POINT { X = screenX, Y = screenY };
        ScreenToClient(hwnd, ref p);
        return p;
    }
}
