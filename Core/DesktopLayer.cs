using System.Runtime.InteropServices;

namespace FoldDesktop.Core;

/// <summary>
/// 把堆叠窗口插到桌面图标层之上、普通应用窗口之下（Rainmeter 同款层级）。
/// </summary>
public static class DesktopLayer
{
    private const uint SMTO_NORMAL = 0x0;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam,
        uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    private static IntPtr? _iconHost;

    /// <summary>找到承载 SHELLDLL_DefView 的 WorkerW（必要时触发 Progman 生成）。</summary>
    public static IntPtr GetIconHost()
    {
        if (_iconHost is { } cached && FindWindowEx(cached, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            return cached;

        var progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
            SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, SMTO_NORMAL, 1000, out _);

        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                found = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        if (found == IntPtr.Zero && progman != IntPtr.Zero &&
            FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
        {
            found = progman; // 部分系统视图直接挂在 Progman 下
        }

        if (found == IntPtr.Zero) return IntPtr.Zero;
        _iconHost = found;
        return found;
    }

    /// <summary>
    /// 把窗口插到图标宿主**正上方**。实测语义：SetWindowPos(x, H) 是把 x 置于 H 之下，
    /// 因此要站到 H 上面，锚必须取 H 的 z 前驱（插到前驱之下 = 紧邻 H 之上）。
    /// 该调用同时把 TOPMOST 窗口降回普通 z 序（收起时清除展开置顶）。
    /// </summary>
    public static bool Attach(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        IntPtr host = GetIconHost();
        if (host == IntPtr.Zero) return false;
        IntPtr anchor = FindZPredecessor(host);
        // host 已是 z 最顶时前驱为空 → anchor=IntPtr.Zero 即 HWND_TOP，语义仍正确
        return SetWindowPos(hwnd, anchor, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    /// <summary>top→bottom 枚举中 target 的上一个窗口（更靠顶的邻居）；找不到返回 Zero。</summary>
    private static IntPtr FindZPredecessor(IntPtr target)
    {
        IntPtr prev = IntPtr.Zero;
        bool found = false;
        EnumWindows((h, _) =>
        {
            if (h == target)
            {
                found = true;
                return false;
            }
            prev = h;
            return true;
        }, IntPtr.Zero);
        return found ? prev : IntPtr.Zero;
    }

    public static void Invalidate() => _iconHost = null;
}
