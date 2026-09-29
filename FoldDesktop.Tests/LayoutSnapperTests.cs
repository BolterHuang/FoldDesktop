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
}
