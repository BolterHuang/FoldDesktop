using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace FoldDesktop.Core;

/// <summary>共享只读壁纸快照，按显示器裁出毛玻璃背景。无需隐藏窗口或等待桌面合成。</summary>
internal static class BackdropCapture
{
    private static Task<BitmapSource?>? _wallpaper;
    public static void Invalidate() => _wallpaper = null;

    public static async Task<ImageBrush?> GetAsync(Rect rect)
    {
        var screen = System.Windows.Forms.Screen.FromPoint(
            new System.Drawing.Point((int)(rect.X + rect.Width / 2), (int)(rect.Y + rect.Height / 2)));
        var bounds = screen.Bounds;
        var bitmap = await (_wallpaper ??= Task.Run(Load));
        if (bitmap == null) return null;
        double scale = Math.Max(bounds.Width / bitmap.Width, bounds.Height / bitmap.Height);
        double left = bounds.Left + (bounds.Width - bitmap.Width * scale) / 2;
        double top = bounds.Top + (bounds.Height - bitmap.Height * scale) / 2;
        return new ImageBrush(bitmap)
        {
            ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill,
            Viewbox = new Rect((rect.X - left) / scale, (rect.Y - top) / scale,
                rect.Width / scale, rect.Height / scale)
        };
    }

    private static BitmapSource? Load()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            if (key?.GetValue("WallPaper") is not string path || !File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 1280;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch { return null; } // 纯色或动态壁纸使用半透明底色
    }
}
