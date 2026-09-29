using System.Windows;

namespace FoldDesktop.Core;

/// <summary>
/// 堆布局吸附与防重叠（纯函数，物理像素坐标）：
/// 1) 先保证与所有堆不重叠（严格相交判定，边界接触合法）；
/// 2) 再做边贴边吸附（留 GapPx 缝隙，SnapPx 阈值），且吸附不得引入新重叠；
/// 3) 终检兜底。「展开除外」：参与计算的是各堆的收起存档矩形。
/// </summary>
public static class LayoutSnapper
{
    public const double SnapPx = 14;
    public const double GapPx = 6;

    public static (double X, double Y) SnapAndAvoid(
        double px, double py, double w, double h, IReadOnlyList<Rect> others)
    {
        // ---- 1) 防重叠到基准位 ----
        var (bx, by) = Avoid(px, py, w, h, others);

        // ---- 2) 吸附（候选必须不引入与任何堆的重叠）----
        // 域规则：横向贴缝要求两堆同行（Y 投影相交）；纵向贴缝要求同列（X 投影相交）；
        // 纯对齐（左对左/右对右/上对上/下对下）无投影要求（成列成行是合理诉求）。
        double sx = bx, sy = by;
        double bestDx = SnapPx + 1, bestDy = SnapPx + 1;
        foreach (var o in others)
        {
            bool rowOverlap = by < o.Bottom && by + h > o.Top;   // 我与他同一行带
            bool colOverlap = bx < o.Right && bx + w > o.Left;   // 我与他同一列带
            foreach (var c in HCandidates(bx, w, o, rowOverlap))
            {
                double d = Math.Abs(c - bx);
                if (d > SnapPx || d >= bestDx) continue;
                if (AnyOverlap(new Rect(c, by, w, h), others)) continue;
                bestDx = d;
                sx = c;
            }
            foreach (var c in VCandidates(by, h, o, colOverlap))
            {
                double d = Math.Abs(c - by);
                if (d > SnapPx || d >= bestDy) continue;
                if (AnyOverlap(new Rect(bx, c, w, h), others)) continue;
                bestDy = d;
                sy = c;
            }
        }

        // ---- 3) 终检 ----
        return Avoid(sx, sy, w, h, others);
    }

    /// <summary>两矩形严格重叠（边界接触不算）。</summary>
    public static bool StrictOverlap(Rect a, Rect b) =>
        !(a.Right <= b.Left || a.Left >= b.Right || a.Bottom <= b.Top || a.Top >= b.Bottom);

    private static bool AnyOverlap(Rect me, IReadOnlyList<Rect> others) =>
        others.Any(o => StrictOverlap(me, o));

    private static (double X, double Y) Avoid(double px, double py, double w, double h, IReadOnlyList<Rect> others)
    {
        // 注意：Rect 是结构体，不能用 FirstOrDefault 判「是否找到」（无匹配返回 default 而非 null）
        var me = new Rect(px, py, w, h);
        for (int guard = 0; guard < others.Count * 4 + 4; guard++)
        {
            bool found = false;
            Rect hit = default;
            foreach (var o in others)
            {
                if (!StrictOverlap(me, o)) continue;
                hit = o;
                found = true;
                break;
            }
            if (!found) return (me.X, me.Y);
            (me.X, me.Y) = PushOut(me, hit, w, h);
            me = new Rect(me.X, me.Y, w, h);
        }
        return (me.X, me.Y);
    }

    private static IEnumerable<double> HCandidates(double px, double w, Rect o, bool rowOverlap)
    {
        yield return o.Left;             // 左对左（对齐，无投影要求）
        if (rowOverlap)
        {
            yield return o.Right + GapPx;    // 我贴在他右边（同行留缝）
            yield return o.Left - GapPx - w; // 我贴在他左边
        }
        yield return o.Right - w;        // 右对右（对齐）
    }

    private static IEnumerable<double> VCandidates(double py, double h, Rect o, bool colOverlap)
    {
        yield return o.Top;              // 上对上（对齐）
        if (colOverlap)
        {
            yield return o.Bottom + GapPx;   // 我贴在他下面（同列留缝）
            yield return o.Top - GapPx - h;  // 我贴在他上面
        }
        yield return o.Bottom - h;       // 下对下（对齐）
    }

    /// <summary>推到与 other 最近的合法边（贴缝），四向取位移最小。</summary>
    private static (double X, double Y) PushOut(Rect me, Rect other, double w, double h)
    {
        var options = new (double X, double Y, double Cost)[]
        {
            (other.Left - GapPx - w, me.Y, Math.Abs(other.Left - GapPx - w - me.X)),
            (other.Right + GapPx, me.Y, Math.Abs(other.Right + GapPx - me.X)),
            (me.X, other.Top - GapPx - h, Math.Abs(other.Top - GapPx - h - me.Y)),
            (me.X, other.Bottom + GapPx, Math.Abs(other.Bottom + GapPx - me.Y)),
        };
        var best = options.OrderBy(o => o.Cost).First();
        return (best.X, best.Y);
    }
}
