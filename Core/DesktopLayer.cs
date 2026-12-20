using System.Runtime.InteropServices;

namespace FoldDesktop.Core;

/// <summary>跟随 Explorer 现有的桌面图标宿主，不主动创建或移动桌面窗口。</summary>
public static class DesktopLayer
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr BeginDeferWindowPos(int count);

    [DllImport("user32.dll")]
    private static extern IntPtr DeferWindowPos(IntPtr batch, IntPtr hwnd, IntPtr after,
        int x, int y, int w, int h, uint flags);

    [DllImport("user32.dll")]
    private static extern bool EndDeferWindowPos(IntPtr batch);

    private const uint GW_HWNDPREV = 3;
    private const uint GW_OWNER = 4;
    private const int GWLP_HWNDPARENT = -8;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOOWNERZORDER = 0x0200;
    private const uint SWP_NOSENDCHANGING = 0x0400;
    // 只有桌面挂载主动改层级，跳过本窗口的 WM_WINDOWPOSCHANGING 保护。
    private const uint OrderFlags = SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_NOSENDCHANGING;
    private static readonly IntPtr HwndBottom = new(1);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr Window, InsertAfter;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    private static IntPtr _iconHost;

    public static IntPtr GetIconHost()
    {
        static bool HasIcons(IntPtr h) => h != IntPtr.Zero &&
            FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero;

        if (HasIcons(_iconHost)) return _iconHost;
        var shell = GetShellWindow();
        if (HasIcons(shell)) return _iconHost = shell;
        var worker = IntPtr.Zero;
        for (int i = 0; i < 128; i++)
        {
            worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null);
            if (worker == IntPtr.Zero) break;
            if (HasIcons(worker)) return _iconHost = worker;
        }
        return _iconHost = IntPtr.Zero;
    }

    public static bool Attach(IntPtr hwnd)
    {
        var host = GetIconHost();
        BindOwner(hwnd, host);
        return PlaceAbove(hwnd, host);
    }

    // “显示桌面”会将图标宿主整体移到堆前方，堆本身可能收不到位置变化消息。
    // 让系统将堆和宿主一起移动。顶层窗口只设置 owner，仍使用原来的屏幕坐标。
    // Explorer 重建宿主后重新绑定。绑定不可用时仍由 EnsureOrder 修复层级。
    private static void BindOwner(IntPtr hwnd, IntPtr host)
    {
        if (hwnd == IntPtr.Zero || host == IntPtr.Zero || hwnd == host || NativeMethods.IsTopmost(host)) return;
        if (GetWindow(hwnd, GW_OWNER) != host)
            NativeMethods.SetWindowLongEx(hwnd, GWLP_HWNDPARENT, host);
    }

    public static bool PlaceAbove(IntPtr hwnd, IntPtr host)
    {
        if (hwnd == IntPtr.Zero || hwnd == host) return false;
        // HWND_BOTTOM 同时清除置顶属性，避免 HWND_NOTOPMOST 先把窗口移到普通窗口最前面。
        if (NativeMethods.IsTopmost(hwnd) &&
            !SetWindowPos(hwnd, HwndBottom, 0, 0, 0, 0, OrderFlags)) return false;
        var previous = host == IntPtr.Zero ? IntPtr.Zero : GetWindow(host, GW_HWNDPREV);
        if (previous == hwnd && !NativeMethods.IsTopmost(host)) return true;
        // Explorer 重建期间找不到安全的插入点。空句柄表示 HWND_TOP，不能传给 SetWindowPos。
        if (previous == IntPtr.Zero || NativeMethods.IsTopmost(previous) || NativeMethods.IsTopmost(host))
            previous = HwndBottom;
        return SetWindowPos(hwnd, previous, 0, 0, 0, 0, OrderFlags);
    }

    // 正常时从桌面向上连续遇到的都是本程序的堆和面板。仅修复脱离这组的窗口，
    // 包括没有 WS_EX_TOPMOST 标志、却已越过资源管理器等普通窗口的情况。
    public static void EnsureOrder(IntPtr host, IEnumerable<IntPtr> windows)
    {
        if (host == IntPtr.Zero || NativeMethods.IsTopmost(host)) return;
        var misplaced = windows.ToHashSet();
        misplaced.Remove(IntPtr.Zero);
        misplaced.Remove(host);
        // 宿主重建时，窗口顺序可能碰巧正确，也需要恢复所属关系。
        foreach (var hwnd in misplaced)
            BindOwner(hwnd, host);
        var current = host;
        while (misplaced.Count > 0)
        {
            current = GetWindow(current, GW_HWNDPREV);
            if (current == IntPtr.Zero || NativeMethods.IsTopmost(current) || !misplaced.Remove(current))
                break;
        }
        // “显示桌面”会一次越过所有堆。合并提交，避免逐个窗口跨帧闪现。
        if (misplaced.Count > 1 && TryPlaceGroup(host, misplaced)) return;
        foreach (var hwnd in misplaced)
            PlaceAbove(hwnd, host);
    }

    private static bool TryPlaceGroup(IntPtr host, HashSet<IntPtr> windows)
    {
        var after = GetWindow(host, GW_HWNDPREV);
        // 层级又变了、没有安全插入点或需要先清除置顶属性时，走单窗保护逻辑。
        if (after == IntPtr.Zero || windows.Contains(after) || NativeMethods.IsTopmost(after)
            || NativeMethods.IsTopmost(host) || windows.Any(NativeMethods.IsTopmost)) return false;

        var batch = BeginDeferWindowPos(windows.Count);
        if (batch == IntPtr.Zero) return false;
        foreach (var hwnd in windows)
        {
            batch = DeferWindowPos(batch, hwnd, after, 0, 0, 0, 0, OrderFlags);
            if (batch == IntPtr.Zero) return false; // 失败时系统已释放整批操作
            after = hwnd;
        }
        return EndDeferWindowPos(batch);
    }

    // 系统显示、还原窗口时可能将 HWND_TOP 转换为具体的相邻窗口句柄。
    // 两种形式都保留原有层级，仍允许移动、缩放、显示和隐藏。
    internal static void PreventRaise(IntPtr lParam)
    {
        var pos = Marshal.PtrToStructure<WindowPos>(lParam);
        if ((pos.Flags & SWP_NOZORDER) != 0) return;
        pos.Flags |= SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER;
        Marshal.StructureToPtr(pos, lParam, false);
    }

    internal static bool OrderChanged(IntPtr lParam) =>
        (Marshal.PtrToStructure<WindowPos>(lParam).Flags & SWP_NOZORDER) == 0;

    public static void Invalidate() => _iconHost = IntPtr.Zero;
}
