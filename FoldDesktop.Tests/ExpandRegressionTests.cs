using System.Windows;
using FoldDesktop.Core;
using Xunit;
using Xunit.Abstractions;

namespace FoldDesktop.Tests;

/// <summary>
/// 回归证据：旧实现（ExpandLift）在本机实际布局下必然重叠，新实现（PlaceExpanded）为零重叠。
/// 这不是实现细节对照，而是「线上观感」的对照——旧式上移量被工作区下缘反推后撞到顶部，
/// 展开面板正好横跨旁边几个堆叠。
/// </summary>
public class ExpandRegressionTests
{
    private readonly ITestOutputHelper _out;
    public ExpandRegressionTests(ITestOutputHelper o) => _out = o;

    private static readonly Rect Area = new(0, 0, 1350, 846);

    /// <summary>旧实现：只在「与展开矩形横向相交、且位于原堆下方」的堆上取最大上移量。</summary>
    private static (double X, double Y) OldExpandLift(
        double px, double py, double w, double h,
        double rowGapPx, double areaTop, double originBottomY, IReadOnlyList<Rect> others)
    {
        double need = 0;
        foreach (var o in others)
        {
            if (o.Right <= px || o.Left >= px + w) continue;
            if (o.Top < originBottomY) continue;
            double deficit = py + h + rowGapPx - o.Top;
            if (deficit > need) need = deficit;
        }
        if (need <= 0) return (px, py);
        return (px, Math.Max(areaTop, py - need));
    }

    [Fact]
    public void OldFormula_OverlapsNeighbours_NewFormulaDoesNot()
    {
        // 实测布局：6 个堆 84x96，同一行紧贴在工作区底部，横向间隔 6px
        double rowY = Area.Bottom - 96;
        var rects = new List<Rect>();
        foreach (var x in new double[] { 620, 705, 793, 881, 969, 1057 })
            rects.Add(new Rect(x, rowY, 84, 96));

        // AI：11 项 → 展开态 444x378
        double w = 444, h = 378;
        int target = 1;                              // 展开「互联网」
        var me = rects[target];
        var others = rects.Where((_, i) => i != target).ToList();
        double gap = me.Height + LayoutSnapper.GapPx;

        var (ox, oy) = OldExpandLift(me.X, me.Y, w, h, gap, Area.Top, me.Y + me.Height, others);
        var oldPanel = new Rect(ox, oy, w, h);
        var oldHits = others.Count(o => LayoutSnapper.StrictOverlap(oldPanel, o));

        var (nx, ny) = LayoutSnapper.PlaceExpanded(me.X, me.Y, w, h, gap, Area, others);
        var newPanel = new Rect(nx, ny, w, h);
        var newHits = others.Count(o => LayoutSnapper.StrictOverlap(newPanel, o));

        _out.WriteLine($"旧: ({ox:0},{oy:0}) 撞到 {oldHits} 个堆叠  ->  {oldPanel}");
        _out.WriteLine($"新: ({nx:0},{ny:0}) 撞到 {newHits} 个堆叠  ->  {newPanel}");

        Assert.True(oldHits > 0, "旧实现应当重现用户的「展开卡片与其它堆叠重叠」");
        Assert.Equal(0, newHits);
    }
}
