using System.Windows;
using FoldDesktop.Core;
using Xunit;
using Xunit.Abstractions;

namespace FoldDesktop.Tests;

/// <summary>用截图里那套布局（1920×1040 工作区、上下两排堆叠）核对展开让位观感。</summary>
public class ExpansionLayoutScenarioTests
{
    private readonly ITestOutputHelper _out;
    public ExpansionLayoutScenarioTests(ITestOutputHelper o) => _out = o;

    private static readonly Rect Area = new(0, 0, 1920, 1040);   // 1080 高 - 40 任务栏

    // 截图里的堆叠：上排四个（互联网/QQ/Spotify/哔哩哔哩/微信区）+ 下排（管理/Apple Music/AI/工具/游戏/编译）
    private static readonly (string Name, Rect R)[] Stacks =
    {
        ("互联网",  new Rect(100, 60, 126, 144)),
        ("QQ",      new Rect(320, 160, 126, 144)),
        ("Spotify", new Rect(500, 160, 126, 144)),
        ("哔哩哔哩", new Rect(660, 160, 126, 144)),
        ("微信",    new Rect(880, 160, 126, 144)),
        ("管理",    new Rect(140, 480, 126, 144)),
        ("Apple Music", new Rect(330, 480, 126, 144)),
        ("AI",      new Rect(500, 480, 126, 144)),
        ("工具",    new Rect(680, 420, 126, 144)),
        ("游戏",    new Rect(900, 480, 126, 144)),
        ("编译",    new Rect(1080, 480, 126, 144)),
    };

    private static (double W, double H) ExpandedPx(int members, double scale = 1.5)
    {
        // 与 StackWindow.ExpandedSize 一致（DIP），再按缩放换算到物理像素
        int cols = Math.Min(4, members);
        int rows = (members + cols - 1) / cols;
        double w = 14 * 2 + cols * 104;
        double h = 14 + 38 + rows * 104 + 14;
        return (Math.Max(w, 240) * scale, h * scale);
    }

    private void Report(string name, Rect origin, int members)
    {
        var (w, h) = ExpandedPx(members);
        double gap = origin.Height + LayoutSnapper.GapPx;
        var others = Stacks.Where(s => s.Name != name).Select(s => s.R).ToList();
        var (x, y) = LayoutSnapper.PlaceExpanded(origin.X, origin.Y, w, h, gap, Area, others);

        var me = new Rect(x, y, w, h);
        var hits = others.Where(o => LayoutSnapper.StrictOverlap(me, o)).ToList();
        _out.WriteLine(
            $"{name,-12} {members}项 expanded={w:0}x{h:0} origin=({origin.X:0},{origin.Y:0}) " +
            $"-> ({x:0},{y:0}) shift=({x - origin.X:0},{y - origin.Y:0}) overlaps={hits.Count}");

        Assert.Empty(hits);
        Assert.InRange(me.Left, Area.Left, Area.Right - w);
        Assert.InRange(me.Top, Area.Top, Area.Bottom - h);
    }

    [Fact]
    public void EveryStackExpandsWithoutCoveringAnyOtherStack()
    {
        foreach (var (name, r) in Stacks)
            Report(name, r, 12);   // 12 项 = 3 行 4 列，展开态较大

        _out.WriteLine("--- 小堆叠（4 项，单行）---");
        foreach (var (name, r) in Stacks)
            Report(name, r, 4);
    }
}
