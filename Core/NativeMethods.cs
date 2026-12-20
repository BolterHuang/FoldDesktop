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

    public static void SetBoundsIfChanged(IntPtr hwnd, System.Windows.Rect bounds)
    {
        var r = GetWindowRectPhysical(hwnd);
        if (r.X == bounds.X && r.Y == bounds.Y && r.W == bounds.Width && r.H == bounds.Height) return;
        SetWindowPos(hwnd, IntPtr.Zero, (int)Math.Round(bounds.X), (int)Math.Round(bounds.Y),
            (int)Math.Round(bounds.Width), (int)Math.Round(bounds.Height), SWP_NOZORDER | SWP_NOACTIVATE);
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

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    public static bool IsWindowVisible(IntPtr hwnd) => IsWindowVisibleNative(hwnd) && !IsIconic(hwnd);

    public static void RestoreWithoutActivation(IntPtr hwnd) => ShowWindow(hwnd, SW_SHOWNOACTIVATE);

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

    // 展开期间只接收异步鼠标通知，避免在全局鼠标钩子内等待 WPF 布局或外部窗口。
    public const int WM_INPUT = 0x00FF;
    private const uint GA_ROOT = 2;
    private const uint GW_HWNDNEXT = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RawDevice
    {
        public ushort Page, Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawMouseInput
    {
        public uint Type, Size;
        public IntPtr Device, Param;
        public uint FlagsAndPadding, Buttons, RawButtons;
        public int X, Y;
        public uint Extra;
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterRawInputDevices(ref RawDevice device, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr handle, uint command, out RawMouseInput input,
        ref uint bytes, uint headerSize);

    [DllImport("user32.dll")]
    private static extern uint GetMessagePos();

    public static void ListenForOutsideClicks(IntPtr target)
    {
        var device = new RawDevice
        {
            Page = 1, Usage = 2, Target = target,
            Flags = target == IntPtr.Zero ? 1u : 0x100u // RIDEV_REMOVE / RIDEV_INPUTSINK
        };
        RegisterRawInputDevices(ref device, 1, (uint)Marshal.SizeOf<RawDevice>());
    }

    public static bool TryGetMouseDown(IntPtr handle, out POINT point)
    {
        point = default;
        uint bytes = (uint)Marshal.SizeOf<RawMouseInput>();
        if (GetRawInputData(handle, 0x10000003, out var input, ref bytes, (uint)(8 + 2 * IntPtr.Size)) == uint.MaxValue
            || input.Type != 0 || (input.Buttons & 0x0005) == 0) return false;
        uint packed = GetMessagePos();
        point = new POINT { X = (short)packed, Y = (short)(packed >> 16) };
        return true;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

    /// <summary>屏幕物理坐标处的根窗口（顶层窗口）。</summary>
    public static IntPtr RootWindowAt(int screenX, int screenY)
    {
        var hwnd = WindowFromPoint(new POINT { X = screenX, Y = screenY });
        if (hwnd == IntPtr.Zero) return IntPtr.Zero;
        var root = GetAncestor(hwnd, GA_ROOT);
        return root == IntPtr.Zero ? hwnd : root;
    }

    /// <summary>该窗口是否属于本进程。</summary>
    public static bool IsOwnProcess(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid != 0 && pid == (uint)Environment.ProcessId;
    }

    /// <summary>target 是否在 anchor 的 z 序之下（更靠底，不含 anchor 自身）。</summary>
    public static bool IsBelowInZOrder(IntPtr anchor, IntPtr target)
    {
        if (anchor == IntPtr.Zero || target == IntPtr.Zero || target == anchor) return false;
        // GW_HWNDNEXT = z 序中更靠下的下一个窗口
        IntPtr h = GetWindow(anchor, GW_HWNDNEXT);
        for (int guard = 0; h != IntPtr.Zero && guard < 4096; guard++)
        {
            if (h == target) return true;
            h = GetWindow(h, GW_HWNDNEXT);
        }
        return false;
    }

    /// <summary>窗口类名（桌面宿主是 Progman / WorkerW）。</summary>
    public static string WindowClassName(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "";
        var sb = new System.Text.StringBuilder(256);
        return GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    private const int SM_CXDOUBLECLK = 36;
    private const int SM_CYDOUBLECLK = 37;

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    /// <summary>系统双击判定：时间（ms）与位移容差（物理像素），与桌面图标双击一致。</summary>
    public static (int TimeMs, int TolX, int TolY) DoubleClickSettings() =>
        ((int)GetDoubleClickTime(), GetSystemMetrics(SM_CXDOUBLECLK), GetSystemMetrics(SM_CYDOUBLECLK));
}
