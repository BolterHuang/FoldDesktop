using System.Windows.Forms;

namespace FoldDesktop.Core;

public static class ScreenUtil
{
    public static string PrimaryDeviceName => Screen.PrimaryScreen?.DeviceName ?? "";

    /// <summary>主屏工作区中心（物理像素），cascade 用于避免多个新堆叠完全重叠。</summary>
    public static (double X, double Y) PhysicalCenterOfPrimary(int cascade)
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        const double w = 84, h = 96;
        double x = area.Left + (area.Width - w) / 2 + cascade * 48;
        double y = area.Top + (area.Height - h) / 2 + cascade * 48;
        // 级联出界时回到中心
        if (x + w > area.Right || y + h > area.Bottom)
        {
            x = area.Left + (area.Width - w) / 2;
            y = area.Top + (area.Height - h) / 2;
        }
        return (x, y);
    }

    /// <summary>把指定物理尺寸的窗口居中到主屏工作区（绕开 WPF CenterScreen 的 DPI 偏差）。</summary>
    public static (double X, double Y) CenterInPrimaryPx(double physW, double physH)
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        double x = area.Left + (area.Width - physW) / 2;
        double y = area.Top + (area.Height - physH) / 2;
        return (x, y);
    }

    /// <summary>把物理坐标窗口夹进最近显示器的工作区；返回修正后的左上角。</summary>
    public static (double X, double Y) ClampToWorkArea(double physX, double physY, double w, double h)
    {
        var best = Screen.AllScreens
            .OrderByDescending(s => IntersectionArea(physX, physY, w, h, s.WorkingArea))
            .First();
        var area = best.WorkingArea;
        double x = Math.Min(Math.Max(physX, area.Left), Math.Max(area.Left, area.Right - w));
        double y = Math.Min(Math.Max(physY, area.Top), Math.Max(area.Top, area.Bottom - h));
        return (x, y);
    }

    private static double IntersectionArea(double x, double y, double w, double h, System.Drawing.Rectangle r)
    {
        double x2 = Math.Min(x + w, r.Right), y2 = Math.Min(y + h, r.Bottom);
        double x1 = Math.Max(x, r.Left), y1 = Math.Max(y, r.Top);
        return Math.Max(0, x2 - x1) * Math.Max(0, y2 - y1);
    }

    public static string DeviceNameAt(double physX, double physY)
    {
        var pt = new System.Drawing.Point((int)physX, (int)physY);
        return Screen.FromPoint(pt).DeviceName;
    }

    /// <summary>物理点所在显示器的工作区（物理像素）。</summary>
    public static System.Drawing.Rectangle WorkAreaAt(double physX, double physY)
    {
        var pt = new System.Drawing.Point((int)physX, (int)physY);
        return Screen.FromPoint(pt).WorkingArea;
    }
}
