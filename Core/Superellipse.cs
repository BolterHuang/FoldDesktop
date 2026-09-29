using System.Windows;
using System.Windows.Media;

namespace FoldDesktop.Core;

/// <summary>
/// iPhone 式超椭圆圆角（squircle）：直边 + n=5 连续曲率转角。
/// 供堆叠框与设置窗口的裁剪、描边、穿透判定共用。
/// </summary>
public static class Superellipse
{
    private const double N = 5;          // 超椭圆指数（越大越接近直角，5 ≈ Apple 曲率）
    private const int SamplesPerCorner = 32;

    /// <summary>半径比例贴近 iOS 图标（约 22.37%），并给上下限。</summary>
    public static double RadiusFor(double w, double h) =>
        Math.Clamp(Math.Min(w, h) * 0.22, 14, 48);

    public static Geometry Create(double w, double h, double r)
    {
        r = Math.Clamp(r, 0, Math.Min(w, h) / 2);
        if (w <= 0 || h <= 0) return Geometry.Empty;
        if (r <= 0.1)
        {
            var rect = new RectangleGeometry(new Rect(0, 0, w, h));
            rect.Freeze();
            return rect;
        }

        double e = 2.0 / N;
        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            ctx.BeginFigure(new Point(r, 0), isFilled: true, isClosed: true);

            // 顶边 → 右上角 → 右边 → 右下角 → 底边 → 左下角 → 左边 → 左上角（顺时针）
            ctx.LineTo(new Point(w - r, 0), true, false);
            Corner(ctx, w - r, r, from: Math.PI / 2, to: 0, sx: 1, sy: -1, r, e);

            ctx.LineTo(new Point(w, h - r), true, false);
            Corner(ctx, w - r, h - r, from: 0, to: Math.PI / 2, sx: 1, sy: 1, r, e);

            ctx.LineTo(new Point(r, h), true, false);
            Corner(ctx, r, h - r, from: Math.PI / 2, to: 0, sx: -1, sy: 1, r, e);

            ctx.LineTo(new Point(0, r), true, false);
            Corner(ctx, r, r, from: 0, to: Math.PI / 2, sx: -1, sy: -1, r, e);
        }
        geom.Freeze();
        return geom;
    }

    private static void Corner(StreamGeometryContext ctx,
        double cx, double cy, double from, double to, double sx, double sy, double r, double e)
    {
        for (int i = 1; i <= SamplesPerCorner; i++)
        {
            double t = from + (to - from) * i / SamplesPerCorner;
            double x = cx + sx * r * Math.Pow(Math.Abs(Math.Cos(t)), e);
            double y = cy + sy * r * Math.Pow(Math.Abs(Math.Sin(t)), e);
            ctx.LineTo(new Point(x, y), true, false);
        }
    }
}
