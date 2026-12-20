using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FoldDesktop.Core;

/// <summary>以图标左上角为原点，保存布局后的名称及其相对位置。</summary>
internal readonly record struct MotionMember(Image Icon, TextBlock Name, BitmapSource Label, Point LabelOffset)
{
    private sealed record LabelCache(string Text, System.Windows.Size Size, DpiScale Dpi, BitmapSource Bitmap);

    public void SetGridVisible(bool visible) => Icon.Opacity = Name.Opacity = visible ? 1 : 0;

    public static MotionMember Capture(WrapPanel panel, int index)
    {
        var cell = (Grid)panel.Children[index];
        var icon = (Image)cell.Children[0];
        var name = (TextBlock)cell.Children[1];
        var dpi = VisualTreeHelper.GetDpi(name);
        // 为阴影保留整像素边距，落位时文字仍对齐物理像素。
        double padX = Math.Ceiling(2 * dpi.DpiScaleX) / dpi.DpiScaleX;
        double padY = Math.Ceiling(2 * dpi.DpiScaleY) / dpi.DpiScaleY;
        var origin = name.TranslatePoint(new Point(-padX, -padY), icon);
        if (!IsCached(name, dpi))
            RenderLabels(panel, index, dpi, padX, padY);
        return new(icon, name, ((LabelCache)name.Tag).Bitmap, origin);
    }

    private static bool IsCached(TextBlock name, DpiScale dpi) =>
        name.Tag is LabelCache cache && cache.Text == name.Text &&
        cache.Size == name.RenderSize && cache.Dpi.Equals(dpi);

    // 隐藏的面板不能直接截图。一次排版一批名称，只同步等待一次 WPF 渲染。
    private static void RenderLabels(WrapPanel panel, int first, DpiScale dpi, double padX, double padY)
    {
        var canvas = new Canvas();
        VisualTreeHelper.SetRootDpi(canvas, dpi);
        int width = 0, height = 0;
        var pending = new List<(TextBlock Name, Int32Rect Area)>();
        for (int i = first; i < Math.Min(first + 32, panel.Children.Count); ++i)
        {
            var name = (TextBlock)((Grid)panel.Children[i]).Children[1];
            if (IsCached(name, dpi)) continue;
            var size = name.RenderSize;
            var area = new Int32Rect(0, height,
                (int)Math.Ceiling((size.Width + 2 * padX) * dpi.DpiScaleX),
                (int)Math.Ceiling((size.Height + 2 * padY) * dpi.DpiScaleY));
            var visual = new TextBlock
            {
                Width = size.Width, Height = size.Height, Text = name.Text,
                FontFamily = name.FontFamily, FontSize = name.FontSize,
                Foreground = name.Foreground, TextAlignment = name.TextAlignment,
                TextWrapping = name.TextWrapping, TextTrimming = name.TextTrimming,
                UseLayoutRounding = name.UseLayoutRounding, SnapsToDevicePixels = name.SnapsToDevicePixels,
                Effect = name.Effect?.CloneCurrentValue()
            };
            Canvas.SetLeft(visual, padX);
            Canvas.SetTop(visual, height / dpi.DpiScaleY + padY);
            canvas.Children.Add(visual);
            pending.Add((name, area));
            width = Math.Max(width, area.Width);
            height += area.Height;
        }
        var extent = new System.Windows.Size(width / dpi.DpiScaleX, height / dpi.DpiScaleY);
        canvas.Measure(extent);
        canvas.Arrange(new Rect(extent));
        var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(canvas);
        bitmap.Freeze();
        foreach (var (name, area) in pending)
        {
            var slice = new CroppedBitmap(bitmap, area);
            slice.Freeze();
            name.Tag = new LabelCache(name.Text, name.RenderSize, dpi, slice);
        }
    }
}

