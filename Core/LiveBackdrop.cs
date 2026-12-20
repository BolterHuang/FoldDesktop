using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace FoldDesktop.Core;

/// <summary>与 WPF 内容窗口相邻的只读背景层。仅在尺寸变化时重建窗口区域。</summary>
internal sealed class LiveBackdrop : IDisposable
{
    private const string Library = "FoldMotion.dll";
    [DllImport(Library)] private static extern int CreateBackdrop(out IntPtr layer, out IntPtr hwnd);
    [DllImport(Library)] private static extern int SetBackdropBlur(IntPtr layer, float radius, float opacity);
    [DllImport(Library)] private static extern void DestroyBackdrop(IntPtr layer);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after,
        int x, int y, int w, int h, uint flags);
    [DllImport("gdi32.dll")] private static extern IntPtr CreatePolygonRgn(NativeMethods.POINT[] points, int count, int mode);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);

    private const uint NoActivate = 0x10, NoOwnerZOrder = 0x200, Show = 0x40, NoZOrder = 0x4;
    private IntPtr _layer;
    public IntPtr Handle { get; }
    private Rect _bounds = Rect.Empty;
    private double _dpi;
    private bool _visible;

    private LiveBackdrop(IntPtr layer, IntPtr handle)
    {
        _layer = layer;
        Handle = handle;
    }

    public static LiveBackdrop? Create()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ||
            RuntimeInformation.ProcessArchitecture != Architecture.X64 || SystemParameters.HighContrast)
            return null;
        try
        {
            return CreateBackdrop(out var layer, out var hwnd) >= 0 ? new(layer, hwnd) : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    public bool SetBlur(double radius, double opacity) =>
        SetBackdropBlur(_layer, (float)radius, (float)opacity) >= 0;

    public void Hide()
    {
        if (_visible) ShowWindow(Handle, 0);
        _visible = false;
    }

    public bool Place(IntPtr foreground, Rect bounds, double dpi)
    {
        if (bounds.Width < 1 || bounds.Height < 1) { Hide(); return true; }
        if (_visible && _bounds == bounds && _dpi == dpi) return true;
        if (_bounds.Size != bounds.Size || _dpi != dpi)
        {
            // 与 WPF 内容裁剪使用同一超椭圆，坐标换成物理像素。
            double radius = Superellipse.RadiusFor(bounds.Width / dpi, bounds.Height / dpi) * dpi;
            var path = Superellipse.Create(bounds.Width, bounds.Height, radius).GetFlattenedPathGeometry();
            var figure = path.Figures[0];
            var points = new List<NativeMethods.POINT>();
            void Add(Point p) => points.Add(new() { X = (int)Math.Round(p.X), Y = (int)Math.Round(p.Y) });
            Add(figure.StartPoint);
            foreach (var segment in figure.Segments)
            {
                if (segment is LineSegment line) Add(line.Point);
                if (segment is PolyLineSegment lines)
                    foreach (var p in lines.Points) Add(p);
            }
            var region = CreatePolygonRgn(points.ToArray(), points.Count, 1);
            if (region == IntPtr.Zero) return false;
            if (SetWindowRgn(Handle, region, true) == 0)
            {
                DeleteObject(region); // 成功时区域归系统所有
                return false;
            }
        }
        if (!SetWindowPos(Handle, foreground, (int)bounds.X, (int)bounds.Y, (int)bounds.Width, (int)bounds.Height,
                NoActivate | NoOwnerZOrder | (_visible ? NoZOrder : Show))) return false;
        _bounds = bounds;
        _dpi = dpi;
        _visible = true;
        return true;
    }

    public void EnsureBehind(IntPtr foreground)
    {
        if (!_visible) return;
        if (GetWindow(Handle, 3) != foreground || !NativeMethods.IsWindowVisible(Handle))
            SetWindowPos(Handle, foreground, 0, 0, 0, 0, NoActivate | NoOwnerZOrder | Show | 0x3);
    }

    public void Dispose()
    {
        if (_layer == IntPtr.Zero) return;
        DestroyBackdrop(_layer);
        _layer = IntPtr.Zero;
    }
}
