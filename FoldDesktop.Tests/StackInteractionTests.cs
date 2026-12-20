using System.Windows;
using FoldDesktop.Core;
using Xunit;

namespace FoldDesktop.Tests;

public class StackInteractionTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void SwitchAcrossRow_LeavesEveryAnchorAccessible(double scale)
    {
        var area = new Rect(-1800 * scale, 0, 1800 * scale, 940 * scale);
        var row = Enumerable.Range(0, 6).Select(i => new Rect(
            (-1200 + i * 90) * scale, (800 + i % 2 * 12) * scale, 84 * scale, 96 * scale)).ToArray();
        foreach (var anchor in row)
        {
            foreach (int n in new[] { 0, 1, 7, 12, 15, 200 })
            {
                var other = row.Except(new[] { anchor }).ToArray();
                var panel = LayoutSnapper.PlacePanel(anchor, area, other, n, scale);
                Assert.True(area.Contains(panel));
                Assert.DoesNotContain(row, r => LayoutSnapper.StrictOverlap(r, panel));
                Assert.Equal(792 * scale, panel.Bottom, 2);
                Assert.InRange(Math.Abs(panel.X + panel.Width / 2 - anchor.X - anchor.Width / 2), 0, 1);
                Assert.Equal(panel, LayoutSnapper.PlacePanel(anchor, area, other.Reverse().ToArray(), n, scale));
            }
        }
    }

    [Fact]
    public void PanelAtTopRight_OpensBelowInsideScreen()
    {
        var area = new Rect(0, 0, 1200, 850);
        var anchor = new Rect(1116, 0, 84, 96);
        var panel = LayoutSnapper.PlacePanel(anchor, area, [], 18, 1);
        Assert.Equal(104, panel.Top);
        Assert.Equal(1200, panel.Right);
        Assert.True(area.Contains(panel));
    }

    [Theory]
    [InlineData("user")]
    [InlineData("common")]
    public void Drop_UpgradesLegacyReferenceAndRestoresOriginal(string desktop)
    {
        string root = TestDataRoot.NewCaseDir();
        var roots = new[] { Path.Combine(root, "user"), Path.Combine(root, "common") };
        string folder = Directory.CreateDirectory(Path.Combine(root, desktop)).FullName;
        string src = Path.Combine(folder, "文档.url");
        File.WriteAllText(src, "[InternetShortcut]\r\nURL=https://example.org/");
        var stack = new StackModel();
        stack.Members.Add(new StackMember { Path = src });
        Assert.True(StoreManager.Add(root, stack, src, roots, () => { }));
        var member = Assert.Single(stack.Members);
        Assert.Equal("moved", member.Kind);
        Assert.False(File.Exists(src));
        Assert.Equal(member.Path, ShortcutResolver.StartInfo(member.Path).FileName);
        StoreManager.RestoreMember(root, stack, member);
        Assert.True(File.Exists(src));
    }

    [Fact]
    public void FailedSave_RollsBackDesktopMoveAndMember()
    {
        string root = TestDataRoot.NewCaseDir();
        string src = Path.Combine(root, "sample.lnk");
        File.WriteAllText(src, "original");
        var stack = new StackModel();
        Assert.Throws<IOException>(() => StoreManager.Add(root, stack, src, [root],
            () => throw new IOException("disk full")));
        Assert.Empty(stack.Members);
        Assert.Equal("original", File.ReadAllText(src));
        Assert.Empty(Directory.GetFiles(StoreManager.StoreDir(root, stack.Id)));
    }

    [Fact]
    public void LockedSource_DoesNotLeavePhantomMember()
    {
        string root = TestDataRoot.NewCaseDir();
        string src = Path.Combine(root, "sample.lnk");
        var stack = new StackModel();
        using var hold = File.Create(src);
        Assert.ThrowsAny<IOException>(() => StoreManager.Add(root, stack, src, [root], () => { }));
        Assert.Empty(stack.Members);
        Assert.True(File.Exists(src));
    }

    [Fact]
    public void NonDesktopDrop_RemainsAReferenceAndDeduplicates()
    {
        string root = TestDataRoot.NewCaseDir();
        string src = Path.Combine(root, "sample.txt");
        File.WriteAllText(src, "test");
        var stack = new StackModel();
        Assert.True(StoreManager.Add(root, stack, src, [], () => { }));
        Assert.False(StoreManager.Add(root, stack, src, [], () => { }));
        Assert.Equal("ref", Assert.Single(stack.Members).Kind);
        Assert.True(File.Exists(src));
    }
}
