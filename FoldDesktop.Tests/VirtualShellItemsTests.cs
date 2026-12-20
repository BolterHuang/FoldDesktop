using System.Windows;
using FoldDesktop.Core;
using Xunit;
using DataObject = System.Windows.DataObject;

namespace FoldDesktop.Tests;

public class VirtualShellItemsTests
{
    [Fact]
    public void TryResolve_ThisPC_MapsToClsid()
    {
        var data = new DataObject();
        data.SetData("FileNameW", new[] { "此电脑" });
        Assert.True(VirtualShellItems.TryResolve(data, out var path));
        Assert.Equal("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", path);
    }

    [Fact]
    public void TryResolve_RecycleBin_MapsToClsid()
    {
        var data = new DataObject();
        data.SetData("FileNameW", "回收站"); // 单字符串形式
        Assert.True(VirtualShellItems.TryResolve(data, out var path));
        Assert.Equal("::{645FF040-5081-101B-9F08-00AA002F954E}", path);
    }

    [Fact]
    public void TryResolve_EnglishName_Works()
    {
        var data = new DataObject();
        data.SetData("FileNameW", new[] { "This PC" });
        Assert.True(VirtualShellItems.TryResolve(data, out var path));
        Assert.Equal("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", path);
    }

    [Fact]
    public void TryResolve_UnknownName_Fails()
    {
        var data = new DataObject();
        data.SetData("FileNameW", new[] { "不存在的东西" });
        Assert.False(VirtualShellItems.TryResolve(data, out _));
    }

    [Fact]
    public void MemberDisplayName_ShellPath_UsesWhitelist()
    {
        Assert.Equal("此电脑",
            VirtualShellItems.MemberDisplayName("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}"));
        Assert.Equal("Steam",
            VirtualShellItems.MemberDisplayName(@"C:\Steam.lnk"));
    }

    [Fact]
    public void LaunchCommand_UsesExplorerShell()
    {
        var (exe, args) = VirtualShellItems.LaunchCommand("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}");
        Assert.Equal("explorer.exe", exe);
        // explorer 惯用语法即 shell:::{CLSID}
        Assert.Equal("shell:::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", args);
    }

    [Fact]
    public async Task IconCache_LoadsSystemVirtualItemIcon()
    {
        // shell32 应能为 ::{CLSID} 取到系统图标
        var icon = await IconCache.LoadAsync("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}");
        Assert.NotNull(icon);
    }
}
