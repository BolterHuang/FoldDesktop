using System.Windows;

namespace FoldDesktop.Core;

/// <summary>
/// 堆布局吸附与防重叠（纯函数，物理像素坐标）：
/// 1) 先保证与所有堆不重叠（严格相交判定，边界接触合法）；
/// 2) 再做边贴边吸附（留 GapPx 缝隙，SnapPx 阈值），且吸附不得引入新重叠；
/// 3) 终检兜底。SnapAndAvoid 只管收起态（参与计算的是各堆的收起存档矩形）；
/// 展开态定位走 PlaceExpanded（展开矩形不得压住任何其它堆叠）。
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

    /// <summary>实际展开时保留原图标。面板跟随整行的上沿或下沿，避免相邻堆切换时上下跳动。</summary>
    public static Rect PlacePanel(Rect anchor, Rect area, IReadOnlyList<Rect> neighbours,
        int members, double scale)
    {
        double gap = Math.Round(8 * scale);
        var obstacles = neighbours.Where(r => StrictOverlap(r, area)).Append(anchor).ToArray();
        int columns = Math.Clamp((int)((area.Width / scale - 32) / 104), 1, Math.Clamp(members, 1, 4));
        int rows = Math.Max(1, (members + columns - 1) / columns);
        double width = Math.Min(area.Width, Math.Ceiling(scale *
            (members == 0 ? 280 : Math.Max(240, 32 + columns * 104))));
        double height = Math.Min(area.Height, Math.Ceiling(scale * (members == 0 ? 148 : 64 + rows * 104)));
        double cx = anchor.X + anchor.Width / 2, cy = anchor.Y + anchor.Height / 2;
        double x = Math.Clamp(Math.Round(cx - width / 2), area.Left, area.Right - width);
        var row = obstacles.Where(o => Math.Abs(o.Top - anchor.Top) <= anchor.Height / 3
            && o.Right > x - gap && o.Left < x + width + gap).ToArray();
        double above = row.Min(o => o.Top) - gap, below = row.Max(o => o.Bottom) + gap;
        double topRoom = above - area.Top, bottomRoom = area.Bottom - below;
        bool up = topRoom >= bottomRoom;
        double freeHeight = Math.Max(topRoom, bottomRoom);
        // 大堆先用可用高度和滚动条，避免整块跳到屏幕另一侧。
        if (height > freeHeight && freeHeight >= 168 * scale)
        {
            height = Math.Floor(freeHeight);
            width = Math.Min(area.Width, width + Math.Ceiling(18 * scale));
            x = Math.Clamp(Math.Round(cx - width / 2), area.Left, area.Right - width);
        }

        var preferred = new Rect(x, up ? above - height : below, width, height);
        bool Fits(Rect r) => area.Contains(r) &&
            !obstacles.Any(o => StrictOverlap(r, Rect.Inflate(o, gap, gap)));
        if (Fits(preferred)) return preferred;
        var opposite = new Rect(x, up ? below : above - height, width, height);
        if (Fits(opposite)) return opposite;

        // 两侧都被挡住时选距图标最近的空位。边缘处的横向滑动也须以图标中心为参照。
        double centeredY = Math.Round(cy - height / 2);
        var pos = FindSpace(x, centeredY, width, height, gap, area, obstacles);
        return new Rect(pos.X, pos.Y, width, height);
    }

    public static (double X, double Y) PlaceExpanded(
        double x0, double y0, double w, double h, double gap, Rect area, IReadOnlyList<Rect> others)
    {
        var start = new Rect(x0, y0, w, h);
        if (area.Contains(start) && !AnyOverlap(start, others)) return (x0, y0);
        return FindSpace(x0, y0, w, h, gap, area, others);
    }

    // 先保留间距，再尝试贴边，最后按工作区内实际遮挡面积选点。遍历时直接保留最优解。
    private static (double X, double Y) FindSpace(double x0, double y0, double w, double h,
        double gap, Rect area, IReadOnlyList<Rect> others)
    {
        double right = Math.Max(area.Left, area.Right - w);
        double bottom = Math.Max(area.Top, area.Bottom - h);
        var best = (X: Math.Clamp(x0, area.Left, right), Y: Math.Clamp(y0, area.Top, bottom));
        double leastOverlap = double.PositiveInfinity, leastTravel = double.PositiveInfinity;
        foreach (double margin in new[] { gap, 0 })
        {
            var xs = new SortedSet<double> { area.Left, right, Math.Clamp(x0, area.Left, right) };
            var ys = new SortedSet<double> { area.Top, bottom, Math.Clamp(y0, area.Top, bottom) };
            foreach (var o in others)
            {
                xs.Add(Math.Clamp(o.Left - margin - w, area.Left, right));
                xs.Add(Math.Clamp(o.Right + margin, area.Left, right));
                ys.Add(Math.Clamp(o.Top - margin - h, area.Top, bottom));
                ys.Add(Math.Clamp(o.Bottom + margin, area.Top, bottom));
            }
            foreach (double x in xs)
            foreach (double y in ys)
            {
                double travel = (x - x0) * (x - x0) + (y - y0) * (y - y0);
                if (leastOverlap == 0 && travel >= leastTravel) continue;
                double overlap = 0;
                foreach (var o in others)
                {
                    double dx = Math.Min(x + w, o.Right + margin) - Math.Max(x, o.Left - margin);
                    double dy = Math.Min(y + h, o.Bottom + margin) - Math.Max(y, o.Top - margin);
                    if (dx > 0 && dy > 0) overlap += dx * dy;
                    if (overlap > leastOverlap || (margin > 0 && overlap > 0)) break;
                }
                if (margin > 0 && overlap > 0) continue;
                if (overlap < leastOverlap || (overlap == leastOverlap && travel < leastTravel))
                {
                    best = (x, y);
                    leastOverlap = overlap;
                    leastTravel = travel;
                }
            }
            if (leastOverlap == 0) break;
        }
        return best;
    }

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
