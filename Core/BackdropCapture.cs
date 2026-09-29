using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace FoldDesktop.Core;

/// <summary>
/// 窗口背后区域截屏（先隐藏自己 + 等 DWM 合成，避免把窗口自身像素截进背景）。
/// </summary>
public static class BackdropCapture
{
    public static void Capture(Window window, FrameworkElement host, Action<BitmapSource> apply)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        try
        {
            if (window.ActualWidth < 10 || window.ActualHeight < 10) return;
            if (host.ActualWidth < 1 || host.ActualHeight < 1) return;

            NativeMethods.HideForCapture(hwnd);
            // 竞态修复：单次 DwmFlush 可能返回「hide 尚未纳入」的当帧（截到窗口自己的旧画面，
            // 展开态窗口大时表现为整块死黑）。睡过一个合成周期再 flush，确保截到 hide 后的新帧。
            NativeMethods.FlushComposition();
            Thread.Sleep(16);
            NativeMethods.FlushComposition();
            try
            {
                Point origin = host.PointToScreen(new Point(0, 0));
                Point far = host.PointToScreen(new Point(host.ActualWidth, host.ActualHeight));
                int x = (int)origin.X, y = (int)origin.Y;
                int w = (int)Math.Ceiling(far.X - origin.X);
                int h = (int)Math.Ceiling(far.Y - origin.Y);
                if (w <= 0 || h <= 0) return;

                using var bmp = new System.Drawing.Bitmap(w, h);
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                    g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h));

                using var ms = new MemoryStream();
                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                ms.Position = 0;
                var src = BitmapFrame.Create(ms,
                    BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                src.Freeze();
                apply(src);
            }
            finally
            {
                NativeMethods.ShowAfterCapture(hwnd);
            }
        }
        catch
        {
            // 桌面不可见（锁定/切换中）等：保留上一帧
            try { NativeMethods.ShowAfterCapture(hwnd); } catch { }
        }
    }
}
