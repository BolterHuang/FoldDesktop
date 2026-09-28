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

    private const uint SWP_NOSIZE = 0x0001;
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
}
