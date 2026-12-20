using System.Windows;

namespace FoldDesktop.Core;

/// <summary>每个图标的起点和落点使用同一坐标系。收起时沿同一条曲线反向采样。</summary>
public readonly record struct StackMotion(Rect Source, Rect Destination, double Delay, bool Vertical)
{
    public const int OpenMs = 390;
    public const int CloseMs = 275;
    public const int SwitchCloseMs = 235;

    public static StackMotion Create(Rect source, Rect destination, Rect grid, bool vertical)
    {
        // 靠外的行先离开堆叠，靠近堆叠的行稍后出发，避免所有图标同步缩放成一块。
        double center = vertical ? destination.Y + destination.Height / 2 : destination.X + destination.Width / 2;
        double relative = vertical ? (center - grid.Top) / grid.Height : (center - grid.Left) / grid.Width;
        bool afterGrid = vertical ? source.Y > grid.Top + grid.Height / 2 : source.X > grid.Left + grid.Width / 2;
        double delay = 0.20 * Math.Clamp(afterGrid ? relative : 1 - relative, 0, 1);
        return new StackMotion(source, destination, delay, vertical);
    }

    public static double Progress(double from, double to, double elapsedMs, int durationMs)
    {
        double delta = Math.Clamp(elapsedMs / durationMs, 0, Math.Abs(to - from));
        return from + (to >= from ? delta : -delta);
    }

    public static double Fade(double progress, double start, double end)
    {
        double t = Math.Clamp((progress - start) / (end - start), 0, 1);
        return t * t * (3 - 2 * t);
    }

    public double OpacityAt(double progress, int index)
    {
        double start = index switch { 0 => 1, 1 => 0.88, 2 => 0.72, _ => 0 };
        return start + (1 - start) * RevealAt(progress);
    }

    // 名称与图标从同一时刻开始显现。收拢后只有三张封面图标仍可见。
    public double RevealAt(double progress) => Fade(progress, Delay, Delay + 0.22);

    public Rect At(double progress)
    {
        if (progress <= Delay) return Source;
        if (progress >= 1) return Destination;
        double t = (progress - Delay) / (1 - Delay);
        double u = t * (0.6 + t * (1.8 - 1.4 * t));
        // 先沿面板方向移出，稍后横向分开，临近目标时减速落位。
        double spread = u * (0.42 + 0.58 * u);
        double dx = Vertical ? spread : u, dy = Vertical ? u : spread;
        double w = Source.Width + (Destination.Width - Source.Width) * u;
        double h = Source.Height + (Destination.Height - Source.Height) * u;
        var from = new Point(Source.X + Source.Width / 2, Source.Y + Source.Height / 2);
        var to = new Point(Destination.X + Destination.Width / 2, Destination.Y + Destination.Height / 2);
        return new Rect(from.X + (to.X - from.X) * dx - w / 2,
                        from.Y + (to.Y - from.Y) * dy - h / 2, w, h);
    }
}
