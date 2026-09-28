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
}
