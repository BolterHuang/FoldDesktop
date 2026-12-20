using FoldDesktop.Core;
using Xunit;

namespace FoldDesktop.Tests;

public class StoreManagerTests
{
    private static string NewFile(string dir, string name, string content = "data")
    {
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void MoveInto_MovesFileAndReturnsDestination()
    {
        string caseDir = TestDataRoot.NewCaseDir();
        string src = NewFile(caseDir, "a.txt");
        string destDir = Path.Combine(caseDir, "store");

        string dest = StoreManager.MoveInto(src, destDir);

        Assert.False(File.Exists(src));
        Assert.True(File.Exists(dest));
        Assert.Equal("data", File.ReadAllText(dest));
        Assert.StartsWith(Path.GetFullPath(destDir), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MoveInto_SameName_GetsNumberedSuffix()
    {
        string caseDir = TestDataRoot.NewCaseDir();
        string sub1 = Path.Combine(caseDir, "from1");
        string sub2 = Path.Combine(caseDir, "from2");
        Directory.CreateDirectory(sub1);
        Directory.CreateDirectory(sub2);
        string src1 = NewFile(sub1, "same.txt", "one");
        string src2 = NewFile(sub2, "same.txt", "two");
        string destDir = Path.Combine(caseDir, "store");

        string dest1 = StoreManager.MoveInto(src1, destDir);
        string dest2 = StoreManager.MoveInto(src2, destDir);

        Assert.Equal("same.txt", Path.GetFileName(dest1));
        Assert.Equal("same (2).txt", Path.GetFileName(dest2));
        Assert.Equal("one", File.ReadAllText(dest1));
        Assert.Equal("two", File.ReadAllText(dest2));
    }

    [Fact]
    public void Restore_PutsFileBackAtOriginalPath()
    {
        string caseDir = TestDataRoot.NewCaseDir();
        string original = Path.Combine(caseDir, "desktop", "icon.lnk");
        Directory.CreateDirectory(Path.GetDirectoryName(original)!);
        File.WriteAllText(original, "shortcut");

        string storePath = StoreManager.MoveInto(original, Path.Combine(caseDir, "store"));
        Assert.False(File.Exists(original));

        StoreManager.Restore(storePath, original);

        Assert.True(File.Exists(original));
        Assert.Equal("shortcut", File.ReadAllText(original));
    }

    [Fact]
    public void Restore_OriginalOccupied_KeepsBothFilesWithSuffix()
    {
        string caseDir = TestDataRoot.NewCaseDir();
        string original = Path.Combine(caseDir, "doc.txt");
        File.WriteAllText(original, "old");
        string storePath = Path.Combine(caseDir, "store", "doc.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(storePath)!);
        File.WriteAllText(storePath, "new");

        StoreManager.Restore(storePath, original);

        Assert.Equal("old", File.ReadAllText(original));
        string conflicted = Path.Combine(caseDir, "doc (2).txt");
        Assert.True(File.Exists(conflicted));
        Assert.Equal("new", File.ReadAllText(conflicted));
    }

    [Fact]
    public void MoveFileIntoStack_ThenRestoreMember_RoundTrip()
    {
        string root = TestDataRoot.NewCaseDir();
        string desktopish = Path.Combine(root, "desktop");
        Directory.CreateDirectory(desktopish);
        string src = Path.Combine(desktopish, "app.lnk");
        File.WriteAllText(src, "lnk");

        var stack = new StackModel { Id = "s1", Name = "测试" };
        var member = StoreManager.MoveFileIntoStack(root, stack, src);

        Assert.NotNull(member);
        Assert.Equal("moved", member!.Kind);
        Assert.Equal(src, member.OriginalPath);
        Assert.True(File.Exists(member.Path));
        Assert.False(File.Exists(src));
        stack.Members.Add(member);

        StoreManager.RestoreMember(root, stack, member);

        Assert.True(File.Exists(src));
        Assert.False(File.Exists(member.Path));
        Assert.Equal("lnk", File.ReadAllText(src));
    }

    [Fact]
    public void DeleteStackStorage_RemovesStoreDirectory()
    {
        string dir = StoreManager.StoreDir(ConfigStore.Root, "stackX");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "f.txt"), "x");

        StoreManager.DeleteStackStorage("stackX");

        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    public void IsOnDesktop_FalseForTempFile()
    {
        string caseDir = TestDataRoot.NewCaseDir();
        string file = NewFile(caseDir, "notepad.lnk");
        Assert.False(StoreManager.IsOnDesktop(file));
    }

    [Fact]
    public void IsOnDesktop_FalseForMissingFile()
    {
        Assert.False(StoreManager.IsOnDesktop(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".lnk")));
    }

    [Fact]
    public void DesktopRoots_ContainsUserAndCommonDesktops()
    {
        var roots = StoreManager.DesktopRoots();
        Assert.NotEmpty(roots);
        Assert.Contains(
            Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.Desktop)),
            roots, StringComparer.OrdinalIgnoreCase);
        string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        if (common.Length > 0)
        {
            Assert.Contains(common, roots, StringComparer.OrdinalIgnoreCase);
            Assert.True(StoreManager.IsOnDesktop(Path.Combine(common, "example.lnk")));
        }
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        Assert.True(StoreManager.IsOnDesktop(Path.Combine(desktop, "app.lnk")));
        Assert.False(StoreManager.IsOnDesktop(Path.Combine(desktop, "sub", "app.lnk")));
    }

    [Fact]
    public void MoveSafe_WhenSourceDeleteFails_LeavesNoCopyWithInPlace()
    {
        // 复制成功但删除失败时，不能同时留下两份（「桌面和堆里都有」的根因之一）。
        // 用目标目录已存在 + 源被独占打开来逼出这条路径。
        string caseDir = TestDataRoot.NewCaseDir();
        string src = NewFile(caseDir, "locked.lnk");
        string destDir = Path.Combine(caseDir, "store");
        Directory.CreateDirectory(destDir);
        string dest = Path.Combine(destDir, "locked.lnk");

        // 复制能否成功取决于 File.Copy 的共享模式；若它也被挡住，那这条路径本身无从构造
        try
        {
            File.Copy(src, dest, overwrite: false);
        }
        catch
        {
            return; // 环境不支持构造该场景：跳过
        }

        // 已证明「复制能成功」，把它清掉，再用独占句柄让删除失败
        File.Delete(dest);
        using var hold = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read);

        bool deleteBlocked;
        try
        {
            File.Delete(src);
            deleteBlocked = false;
        }
        catch
        {
            deleteBlocked = true;
        }

        if (!deleteBlocked)
        {
            // 当前环境删得掉（共享模式差异）：无法构造该失败路径，跳过
            File.Delete(src);
            return;
        }

        Assert.ThrowsAny<Exception>(() => StoreManager.MoveSafe(src, dest));

        // 源必须还在（没丢文件），复制出来的那份必须已被清掉（不留重复）
        Assert.True(File.Exists(src), "源文件不能被删掉");
        Assert.False(File.Exists(dest), "删除失败时不能留下 store 里的副本");
    }

    [Fact]
    public void DesktopFolder_RoundTripKeepsContents()
    {
        var dir = TestDataRoot.NewCaseDir();
        var folder = Directory.CreateDirectory(Path.Combine(dir, "folder")).FullName;
        var path = NewFile(folder, "child.txt");
        var stored = StoreManager.MoveInto(folder, Path.Combine(dir, "store"));
        Assert.False(Directory.Exists(folder));
        StoreManager.Restore(stored, folder);
        Assert.Equal("data", File.ReadAllText(path));
    }
}
