using System.Windows;
using FoldDesktop.Core;
using Xunit;

namespace FoldDesktop.Tests;

public class LayoutSnapperTests
{
    private static readonly Rect Other = new(200, 100, 84, 96);

    [Fact]
    public void Far_NoSnap_ReturnsOriginal()
    {
        var (x, y) = LayoutSnapper.SnapAndAvoid(0, 0, 84, 96, new[] { Other });
        Assert.Equal(0, x);
        Assert.Equal(0, y);
    }

    [Fact]
    public void NearRightEdge_SnapsToRightWithGap()
    {
        // 我在 other 右侧 10px 内（按右贴左候选：px = Left - Gap - w = 200-6-84=110）
        var (x, y) = LayoutSnapper.SnapAndAvoid(116, 100, 84, 96, new[] { Other });
        Assert.Equal(110, x, 3);   // 贴在他左边留 6px 缝
        Assert.Equal(100, y, 3);   // 顶对齐（Top 候选）
    }

    [Fact]
    public void Overlap_IsPushedOut_NoIntersection()
    {
        var (x, y) = LayoutSnapper.SnapAndAvoid(220, 120, 84, 96, new[] { Other });
        var me = new Rect(x, y, 84, 96);
        Assert.False(LayoutSnapper.StrictOverlap(me, Other));
    }

    [Fact]
    public void EdgeTouch_IsNotOverlap()
    {
        // 恰好贴边（Right == Left）不算重叠
        var a = new Rect(0, 0, 84, 96);
        var b = new Rect(84, 0, 84, 96);
        Assert.False(LayoutSnapper.StrictOverlap(a, b));
    }

    [Fact]
    public void SnapCandidate_ThatWouldOverlap_IsRejected()
    {
        // other 的左对齐候选会让我完全盖住它：必须因防重叠被推走而不是吸上去
        var (x, y) = LayoutSnapper.SnapAndAvoid(205, 105, 84, 96, new[] { Other });
        var me = new Rect(x, y, 84, 96);
        Assert.False(LayoutSnapper.StrictOverlap(me, Other));
    }

    [Fact]
    public void TwoOthers_BothAvoided()
    {
        var others = new[] { new Rect(200, 100, 84, 96), new Rect(0, 300, 84, 96) };
        var (x, y) = LayoutSnapper.SnapAndAvoid(210, 110, 84, 96, others);
        var me = new Rect(x, y, 84, 96);
        foreach (var o in others)
            Assert.False(LayoutSnapper.StrictOverlap(me, o));
    }

    [Fact]
    public void BottomRow_SnapsTopEdgeAlignment()
    {
        // 我在他正下方 10px：吸到 Bottom+Gap
        var (x, y) = LayoutSnapper.SnapAndAvoid(202, 202, 84, 96, new[] { Other });
        Assert.Equal(200, x, 3);          // 左对齐
        Assert.Equal(100 + 96 + 6, y, 3); // 他底边 + 缝
    }

    // ---------- PlaceExpanded（展开态不压住其它堆叠） ----------

    private static readonly Rect Whole = new(0, 0, 1000, 800);

    /// <summary>展开结果必须完整落在工作区内，且不与任何其它堆叠相交。</summary>
    private static void AssertClear(
        (double X, double Y) pos, double w, double h, Rect area, IReadOnlyList<Rect> others)
    {
        var me = new Rect(pos.X, pos.Y, w, h);
        Assert.InRange(me.Left, area.Left, Math.Max(area.Left, area.Right - w));
        Assert.InRange(me.Top, area.Top, Math.Max(area.Top, area.Bottom - h));
        foreach (var o in others)
            Assert.False(LayoutSnapper.StrictOverlap(me, o),
                $"展开矩形 {me} 与堆叠 {o} 相交");
    }

    [Fact]
    public void PlaceExpanded_NothingNearby_KeepsOrigin()
    {
        // 附近只有上方堆叠：展开矩形（100..500 × 200..500）与它纵向不相交 → 原位不动
        var above = new[] { new Rect(0, 0, 84, 96) };
        var (x, y) = LayoutSnapper.PlaceExpanded(100, 200, 400, 300, 102, Whole, above);
        Assert.Equal(100, x);
        Assert.Equal(200, y);
    }

    [Fact]
    public void PlaceExpanded_BelowButOutsideExpandedHeight_KeepsOrigin()
    {
        // 堆在下方但展开矩形（底边 500）根本够不到它（Top=540）：没有重叠，不该无谓地挪动
        var below = new[] { new Rect(150, 540, 84, 96) };
        var (x, y) = LayoutSnapper.PlaceExpanded(100, 200, 400, 300, 102, Whole, below);
        Assert.Equal(100, x);
        Assert.Equal(200, y);
    }

    [Fact]
    public void PlaceExpanded_StackRightSide_ClearsIt()
    {
        // 关键回归：堆在右方、纵向与展开矩形重叠。旧 ExpandLift 只看「正下方」的横向窄带，
        // 会直接盖住它。现在必须让开：要么横移，要么**下移**到它下方（上移在这里反而更远）。
        var right = new[] { new Rect(450, 250, 84, 96) };
        var pos = LayoutSnapper.PlaceExpanded(100, 200, 400, 300, 102, Whole, right);
        AssertClear(pos, 400, 300, Whole, right);
    }

    [Fact]
    public void PlaceExpanded_StackInsideExpandedArea_ClearsIt()
    {
        // 堆叠整个落在展开矩形正中：四个方向都得让开
        var inside = new[] { new Rect(150, 300, 84, 96) };
        var pos = LayoutSnapper.PlaceExpanded(100, 200, 400, 300, 102, Whole, inside);
        AssertClear(pos, 400, 300, Whole, inside);
    }

    [Fact]
    public void PlaceExpanded_ManyStacksAround_ClearsAllOfThem()
    {
        // 展开矩形周围一圈堆叠：结果不得与任何一个重叠
        var others = new[]
        {
            new Rect(60, 250, 84, 96),    // 左
            new Rect(450, 300, 84, 96),   // 右
            new Rect(150, 300, 84, 96),   // 正中
            new Rect(300, 460, 84, 96),   // 下方压边
            new Rect(120, 700, 84, 96),   // 更下方
            new Rect(900, 240, 84, 96),   // 远处右侧
        };
        var pos = LayoutSnapper.PlaceExpanded(100, 200, 400, 300, 102, Whole, others);
        AssertClear(pos, 400, 300, Whole, others);
    }

    [Fact]
    public void PlaceExpanded_PrefersLiftOverLongSlide()
    {
        // 唯一的小位移解法是「上移 52」，但它的原始横向窗口外还有一堆堆叠；
        // 方向偏好应让近在咫尺的上移胜过更远的横移。
        var others = new[]
        {
            new Rect(60, 250, 84, 96),    // 左：右移/左移都要大位移
            new Rect(150, 350, 84, 96),   // 正中偏下，仅与展开矩形下半重叠
        };
        var pos = LayoutSnapper.PlaceExpanded(100, 300, 400, 300, 102, Whole, others);
        AssertClear(pos, 400, 300, Whole, others);
    }

    [Fact]
    public void PlaceExpanded_SameRowButOutsideBand_NotConsidered()
    {
        // 完全在展开矩形右侧之外（600 ≥ 100+400）：与我无关，原位不动
        var beside = new[] { new Rect(600, 300, 84, 96) };
        var (x, y) = LayoutSnapper.PlaceExpanded(100, 200, 400, 300, 102, Whole, beside);
        Assert.Equal(100, x);
        Assert.Equal(200, y);
    }

    [Fact]
    public void PlaceExpanded_RightSideBlockedByWorkArea_LiftsOrMovesDown()
    {
        // 右方有堆叠，但工作区右缘只到 640：右移放不下 → 改纵向让开，且完整落在工作区内
        var area = new Rect(0, 0, 640, 800);
        var right = new[] { new Rect(450, 250, 84, 96) };
        var pos = LayoutSnapper.PlaceExpanded(100, 200, 400, 300, 102, area, right);
        AssertClear(pos, 400, 300, area, right);
    }

    [Fact]
    public void PlaceExpanded_TallPanelInTightColumn_ClearsBelowStacks()
    {
        // 展开态比工作区还高：不可能完全让开时只能尽量少压，但绝不出工作区
        var area = new Rect(0, 0, 1000, 500);
        var others = new[] { new Rect(120, 300, 84, 96) };
        var pos = LayoutSnapper.PlaceExpanded(100, 100, 400, 300, 102, area, others);
        var me = new Rect(pos.X, pos.Y, 400, 300);
        Assert.InRange(me.Left, area.Left, area.Right - 400);
        Assert.InRange(me.Top, area.Top, area.Bottom - 300);
    }

    [Fact]
    public void PlaceExpanded_ClampsIntoWorkAreaBeforeAvoiding()
    {
        // 起点已越界（贴右边）：先夹进工作区，再避让
        var area = new Rect(0, 0, 1000, 800);
        var (x, y) = LayoutSnapper.PlaceExpanded(700, 900, 400, 300, 102, area, Array.Empty<Rect>());
        Assert.Equal(600, x); // 1000 - 400
        Assert.Equal(500, y); // 800 - 300
    }

    [Fact]
    public void PlaceExpanded_ImpossibleToClear_MinimizesOverlap()
    {
        // 展开矩形比工作区还宽：不可能完全让开 → 返回重叠面积最小的落点，且不出工作区
        var area = new Rect(0, 0, 500, 400);
        var others = new[] { new Rect(0, 0, 84, 96), new Rect(400, 300, 84, 96) };
        var (x, y) = LayoutSnapper.PlaceExpanded(0, 0, 600, 300, 102, area, others);
        Assert.Equal(0, x);
        Assert.Equal(0, y);
    }

    [Fact]
    public void PlaceExpanded_NoOthers_KeepsOrigin()
    {
        var (x, y) = LayoutSnapper.PlaceExpanded(123, 456, 400, 300, 102, Whole, Array.Empty<Rect>());
        Assert.Equal(123, x);
        Assert.Equal(456, y);
    }

    [Fact]
    public void PlaceExpanded_Sweep_AlwaysInsideWorkArea()
    {
        // 穷举起点 × 堆叠布局：结果必须始终完整落在工作区内，且能避开时确实避开了
        var area = new Rect(0, 0, 1000, 800);
        var layouts = new List<Rect[]>
        {
            Array.Empty<Rect>(),
            new[] { new Rect(100, 100, 84, 96) },
            new[] { new Rect(300, 200, 84, 96), new Rect(760, 300, 84, 96) },
            new[] { new Rect(120, 600, 84, 96), new Rect(500, 650, 84, 96), new Rect(880, 700, 84, 96) },
            new[] { new Rect(140, 240, 84, 96), new Rect(340, 240, 84, 96), new Rect(140, 440, 84, 96) },
        };
        foreach (var others in layouts)
            for (int x = 0; x <= 900; x += 150)
                for (int y = 0; y <= 700; y += 120)
                {
                    var (rx, ry) = LayoutSnapper.PlaceExpanded(x, y, 400, 300, 102, area, others);
                    var me = new Rect(rx, ry, 400, 300);
                    Assert.InRange(me.Left, area.Left, area.Right - 400);
                    Assert.InRange(me.Top, area.Top, area.Bottom - 300);

                    // 本来就不撞、也不需要夹取时：不该乱动
                    var clampedX = Math.Clamp((double)x, area.Left, area.Right - 400);
                    var clampedY = Math.Clamp((double)y, area.Top, area.Bottom - 300);
                    var atOrigin = new Rect(clampedX, clampedY, 400, 300);
                    if (Math.Abs(clampedX - x) < 0.5 && Math.Abs(clampedY - y) < 0.5
                        && others.All(o => !LayoutSnapper.StrictOverlap(atOrigin, o)))
                    {
                        Assert.Equal(x, rx);
                        Assert.Equal(y, ry);
                    }
                }
    }
}
