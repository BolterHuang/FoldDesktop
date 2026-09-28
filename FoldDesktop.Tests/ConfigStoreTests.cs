using FoldDesktop.Core;
using Xunit;

namespace FoldDesktop.Tests;

public class ConfigStoreTests
{
    [Fact]
    public void Settings_RoundTrip_PersistsValues()
    {
        ConfigStore.Load();
        ConfigStore.Settings.BlurRadius = 33;
        ConfigStore.Settings.BorderWidth = 2.5;
        ConfigStore.Settings.Autostart = true;
        ConfigStore.SaveSettings();

        ConfigStore.Load();

        Assert.Equal(33, ConfigStore.Settings.BlurRadius);
        Assert.Equal(2.5, ConfigStore.Settings.BorderWidth);
        Assert.True(ConfigStore.Settings.Autostart);
    }

    [Fact]
    public void Stacks_RoundTrip_KeepsMembersAndPosition()
    {
        ConfigStore.Load();
        ConfigStore.Stacks.Clear();
        ConfigStore.SaveStacks();

        var stack = ConfigStore.CreateStack("工作", physicalCenter: false);
        stack.X = 123;
        stack.Y = 456;
        stack.Monitor = @"\\.\DISPLAY1";
        stack.Members.Add(new StackMember { Kind = "ref", Path = @"C:\apps\a.exe" });
        stack.Members.Add(new StackMember
        {
            Kind = "moved",
            Path = @"C:\store\b.lnk",
            OriginalPath = @"C:\Users\x\Desktop\b.lnk",
        });
        ConfigStore.SaveStacks();

        ConfigStore.Load();

        var loaded = Assert.Single(ConfigStore.Stacks);
        Assert.Equal("工作", loaded.Name);
        Assert.Equal(123, loaded.X);
        Assert.Equal(456, loaded.Y);
        Assert.Equal(2, loaded.Members.Count);
        Assert.Equal("moved", loaded.Members[1].Kind);
        Assert.Equal(@"C:\Users\x\Desktop\b.lnk", loaded.Members[1].OriginalPath);
    }

    [Fact]
    public void CreateStack_SetsUniqueIds()
    {
        ConfigStore.Load();
        ConfigStore.Stacks.Clear();

        var a = ConfigStore.CreateStack("一", physicalCenter: false);
        var b = ConfigStore.CreateStack("二", physicalCenter: false);

        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(2, ConfigStore.Stacks.Count);
        ConfigStore.Stacks.Clear();
        ConfigStore.SaveStacks();
    }

    [Fact]
    public void Load_CorruptFile_FallsBackToDefaults()
    {
        ConfigStore.Load();
        File.WriteAllText(Path.Combine(ConfigStore.Root, "settings.json"), "{{{ not json");

        ConfigStore.Load();

        Assert.NotNull(ConfigStore.Settings);
        Assert.True(ConfigStore.Settings.BlurRadius >= 0);
    }

    [Fact]
    public void DeleteStack_RestoresMovedMembers_AndRemovesFromList()
    {
        ConfigStore.Load();
        ConfigStore.Stacks.Clear();

        string desktopish = Path.Combine(ConfigStore.Root, "fake_desktop");
        Directory.CreateDirectory(desktopish);
        string src = Path.Combine(desktopish, "x.lnk");
        File.WriteAllText(src, "x");

        var stack = ConfigStore.CreateStack("临时", physicalCenter: false);
        var member = StoreManager.MoveFileIntoStack(ConfigStore.Root, stack, src);
        Assert.NotNull(member);
        stack.Members.Add(member!);
        ConfigStore.SaveStacks();

        ConfigStore.DeleteStack(stack);

        Assert.True(File.Exists(src));
        Assert.Empty(ConfigStore.Stacks);
        Assert.False(Directory.Exists(StoreManager.StoreDir(ConfigStore.Root, stack.Id)));
    }

    [Fact]
    public void DeleteStack_RestoreFails_KeepsStoreFilesAndReportsFailure()
    {
        ConfigStore.Load();
        ConfigStore.Stacks.Clear();

        var stack = ConfigStore.CreateStack("故障", physicalCenter: false);
        string storeDir = StoreManager.StoreDir(ConfigStore.Root, stack.Id);
        Directory.CreateDirectory(storeDir);
        string stored = Path.Combine(storeDir, "keep.lnk");
        File.WriteAllText(stored, "precious");
        stack.Members.Add(new StackMember
        {
            Kind = "moved",
            Path = stored,
            // 非法路径：还原必然失败
            OriginalPath = @"C:\fd<test>\keep.lnk",
        });

        int failed = ConfigStore.DeleteStack(stack);

        Assert.True(failed > 0);
        Assert.True(File.Exists(stored), "还原失败时 store 里的文件必须保留，绝不能被删");
        Assert.DoesNotContain(stack, ConfigStore.Stacks);
    }
}
