namespace FoldDesktop.Core;

/// <summary>
/// moved 成员的物理文件收纳与还原：全部为真实文件操作，纯逻辑可单测。
/// </summary>
public static class StoreManager
{
    public static string StoreDir(string root, string stackId) =>
        Path.Combine(root, "store", stackId);

    /// <summary>把文件安全移动到目标目录，处理同名冲突与跨卷回退。返回目标路径。</summary>
    public static string MoveInto(string sourcePath, string destDir)
    {
        Directory.CreateDirectory(destDir);
        string dest = UniqueDestination(destDir, Path.GetFileName(sourcePath));
        MoveSafe(sourcePath, dest);
        return dest;
    }

    /// <summary>唯一目标路径：冲突时追加 " (2)"、" (3)"…</summary>
    public static string UniqueDestination(string destDir, string fileName)
    {
        string dest = Path.Combine(destDir, fileName);
        if (!File.Exists(dest) && !Directory.Exists(dest)) return dest;

        string name = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        for (int i = 2; ; i++)
        {
            string candidate = Path.Combine(destDir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
    }

    /// <summary>跨卷回退：File.Move 抛 IOException 时 复制+删除。</summary>
    public static void MoveSafe(string sourcePath, string destPath)
    {
        try
        {
            File.Move(sourcePath, destPath);
        }
        catch (IOException)
        {
            File.Copy(sourcePath, destPath, overwrite: false);
            File.Delete(sourcePath);
        }
    }

    /// <summary>把 store 内文件还原到 originalPath；原路径被占用则在同目录改名还原。</summary>
    public static void Restore(string storePath, string originalPath)
    {
        if (!File.Exists(storePath)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(originalPath)!);
        string dest = File.Exists(originalPath)
            ? UniqueDestination(Path.GetDirectoryName(originalPath)!, Path.GetFileName(originalPath))
            : originalPath;
        MoveSafe(storePath, dest);
    }

    /// <summary>移入并登记 moved 成员；失败返回 null（不登记）。</summary>
    public static StackMember? MoveFileIntoStack(string root, StackModel stack, string sourcePath)
    {
        string storePath = MoveInto(sourcePath, StoreDir(root, stack.Id));
        return new StackMember
        {
            Kind = "moved",
            Path = storePath,
            OriginalPath = sourcePath,
        };
    }

    public static void RestoreMember(string root, StackModel stack, StackMember member)
    {
        if (member.Kind == "moved" && !string.IsNullOrEmpty(member.OriginalPath))
            Restore(member.Path, member.OriginalPath);
    }

    /// <summary>还原全部 moved 成员；返回失败数（失败成员保留登记，文件留在 store）。</summary>
    public static int RestoreAll(StackModel stack)
    {
        int failed = 0;
        foreach (var member in stack.Members.Where(m => m.Kind == "moved").ToList())
        {
            try
            {
                RestoreMember(ConfigStore.Root, stack, member);
                stack.Members.Remove(member);
            }
            catch
            {
                failed++; // 保留成员登记，store 文件不删——绝不能吞掉失败还把文件删了
            }
        }
        return failed;
    }

    public static void DeleteStackStorage(string stackId)
    {
        try
        {
            string dir = StoreDir(ConfigStore.Root, stackId);
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // 被占用等：残留空目录无害，绝不因清理失败而崩溃
        }
    }

    /// <summary>仅桌面根目录下的文件算「桌面图标」（子文件夹内不算）。</summary>
    public static bool IsOnDesktop(string path)
    {
        try
        {
            string desktop = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.Desktop))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (dir == null) return false;
            dir = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(dir, desktop, StringComparison.OrdinalIgnoreCase) && File.Exists(path);
        }
        catch
        {
            return false;
        }
    }
}
