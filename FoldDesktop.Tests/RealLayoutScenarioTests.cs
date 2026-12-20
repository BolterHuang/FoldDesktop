using System.Windows;
using FoldDesktop.Core;
using Xunit;
using Xunit.Abstractions;

namespace FoldDesktop.Tests;

/// <summary>
/// 用「当前机器实测的窗口矩形」核对展开避让：全部 6 个堆排在屏幕底部同一行，
/// 彼此只隔 6px，展开面板（444~534 高、444 宽）在横向上根本塞不进行间空隙，
/// 只能整体挪到行外。本测试断言无论如何都不与任何堆叠相交。
/// </summary>
public class RealLayoutScenarioTests
{
    private readonly ITestOutputHelper _out;
    public RealLayoutScenarioTests(ITestOutputHelper o) => _out = o;

    private static readonly Rect Area = new(0, 0, 1350, 846);

    // 实测：窗口 84x96 物理像素（100% 缩放），工作区 0,0-1350,846；    // 各堆 x 取实测值，y 统一放在工作区底部一行（实测即被夹到底缘）。
    private static readonly (string Name, double X, int Members)[] Stacks =
    {
        ("管理",   620, 10),
        ("互联网", 705, 7),
        ("AI",     793, 11),
        ("工具",   881, 16),
        ("游戏",   969, 8),
        ("编译",   1057, 13),
    };

    /// <summary>与 StackWindow.ExpandedSize 完全一致的展开尺寸（DIP == 物理像素，缩放 100%）。</summary>
    private static (double W, double H) ExpandedSize(int n)
    {
        if (n == 0) return (300, 160);
        int cols = Math.Min(4, n);
        int rows = (n + cols - 1) / cols;
        double w = 14 * 2 + cols * 104;
        double h = 14 + 38 + rows * 104 + 14;
        return (Math.Max(w, 240), h);
    }

    [Fact]
    public void EveryStackExpandsClearOfTheWholeRow()
    {
        // 把这一行摆在离工作区底部一行卡片的位置（实测 y≈907 是窗口底边被夹到工作区下缘的结果）
        double rowY = Area.Bottom - 96;
        var rects = Stacks.Select(s => new Rect(s.X, rowY, 84, 96)).ToList();

        for (int i = 0; i < Stacks.Length; i++)
        {
            var me = rects[i];
            var others = rects.Where((_, j) => j != i).ToList();
            var (w, h) = ExpandedSize(Stacks[i].Members);
            double gap = me.Height + LayoutSnapper.GapPx;

            var (x, y) = LayoutSnapper.PlaceExpanded(me.X, me.Y, w, h, gap, Area, others);
            var panel = new Rect(x, y, w, h);

            var hits = others.Where(o => LayoutSnapper.StrictOverlap(panel, o)).ToList();
            _out.WriteLine(
                $"{Stacks[i].Name,-8} {Stacks[i].Members,2}项 {w:0}x{h:0} " +
                $"origin=({me.X:0},{me.Y:0}) -> ({x:0},{y:0}) " +
                $"dx={x - me.X:0} dy={y - me.Y:0} overlaps={hits.Count}");

            Assert.True(hits.Count == 0,
                $"{Stacks[i].Name} 的展开面板与 {hits.Count} 个堆叠相交");
            Assert.InRange(panel.Left, Area.Left, Area.Right - w);
            Assert.InRange(panel.Top, Area.Top, Area.Bottom - h);
        }
    }

    [Fact]
    public void TightRow_StillNeverOverlaps_EvenWhenPanelIsWiderThanTheGaps()
    {
        // 极端情形：6 个堆紧贴成一排（间隔仅 6px），面板 444 宽 → 行间绝对塞不下，
        // 必须整体挪到行外；但无论如何不得与任何堆叠相交。
        double rowY = Area.Bottom - 96;
        var rects = Stacks.Select(s => new Rect(s.X, rowY, 84, 96)).ToList();
        for (int members = 1; members <= 20; members++)
        {
            var (w, h) = ExpandedSize(members);
            for (int i = 0; i < rects.Count; i++)
            {
                var others = rects.Where((_, j) => j != i).ToList();
                var (x, y) = LayoutSnapper.PlaceExpanded(
                    rects[i].X, rects[i].Y, w, h, 96 + LayoutSnapper.GapPx, Area, others);
                var panel = new Rect(x, y, w, h);
                Assert.DoesNotContain(others, o => LayoutSnapper.StrictOverlap(panel, o));
                Assert.InRange(panel.Left, Area.Left, Area.Right - w);
                Assert.InRange(panel.Top, Area.Top, Area.Bottom - h);
            }
        }
    }
}
