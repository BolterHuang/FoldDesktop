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
        string dest = UniqueDestination(destDir, Path.GetFileName(Path.TrimEndingDirectorySeparator(sourcePath)));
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

    // File.Move 在 Windows 跨卷时可能已经复制成功但没有删除源文件。
    // 同卷仅重命名，跨卷显式复制并验证删除。不对被锁定的文件做无条件复制。
    public static void MoveSafe(string sourcePath, string destPath)
    {
        bool directory = Directory.Exists(sourcePath);
        if (directory)
        {
            Directory.Move(sourcePath, destPath);
            return;
        }
        if (string.Equals(Path.GetPathRoot(Path.GetFullPath(sourcePath)),
            Path.GetPathRoot(Path.GetFullPath(destPath)), StringComparison.OrdinalIgnoreCase))
        {
            File.Move(sourcePath, destPath);
        }
        else
        {
            File.Copy(sourcePath, destPath, overwrite: false);
            try { File.Delete(sourcePath); }
            catch
            {
                File.Delete(destPath);
                throw;
            }
        }
        if (File.Exists(sourcePath) || !File.Exists(destPath))
            throw new IOException("移动未完成，请检查源文件和收纳目录。");
    }

    /// <summary>把 store 内文件还原到 originalPath；原路径被占用则在同目录改名还原。</summary>
    public static void Restore(string storePath, string originalPath)
    {
        if (!Path.Exists(storePath)) return;
        string dir = Path.GetDirectoryName(originalPath)!;
        Directory.CreateDirectory(dir);
        string dest = UniqueDestination(dir, Path.GetFileName(originalPath));
        MoveSafe(storePath, dest);
    }

    /// <summary>移动成功才返回可登记的成员。</summary>
    public static StackMember MoveFileIntoStack(string root, StackModel stack, string sourcePath)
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
        {
            try { Restore(member.Path, member.OriginalPath); }
            catch (UnauthorizedAccessException) when (IsPublicDesktop(member.OriginalPath))
            {
                // 普通用户经常可以移出公共桌面，但没有在该目录新建文件的权限。
                var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (string.IsNullOrEmpty(desktop)) throw;
                Restore(member.Path, Path.Combine(desktop, Path.GetFileName(member.OriginalPath)));
            }
        }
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

    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    public static IReadOnlyList<string> DesktopRoots() =>
        new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory }
            .Select(f => Environment.GetFolderPath(f)).Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))).Distinct(Paths).ToArray();

    private static bool IsPublicDesktop(string path) => Paths.Equals(Path.GetDirectoryName(path),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));

    public static bool IsOnDesktop(string path) => IsOnDesktop(path, DesktopRoots());

    public static bool IsOnDesktop(string path, IReadOnlyList<string> roots)
    {
        if (!Path.IsPathFullyQualified(path)) return false;
        string? dir = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
        return dir != null && roots.Any(root => Paths.Equals(dir, Path.TrimEndingDirectorySeparator(root)));
    }

    /// <summary>拖入与设置页共用。处理旧引用、重装后重建的图标及配置落盘失败。</summary>
    public static bool Add(string root, StackModel stack, string path, IReadOnlyList<string> desktops,
        Action save)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Path.Exists(path)) throw new FileNotFoundException("文件已不存在，请重新选择。", path);
        bool desktop = IsOnDesktop(path, desktops);
        var known = stack.Members.FirstOrDefault(m => Paths.Equals(m.Path, path) ||
            Paths.Equals(m.OriginalPath, path));
        if (known != null && !desktop) return false;
        if (known?.Kind == "moved" && Path.Exists(known.Path))
        {
            if (Paths.Equals(known.Path, path)) return false;
            // 安装器可能重新生成同名文件。保留已经收纳的原件，防止覆盖或丢失。
            throw new IOException("已有同名原件，请先将旧成员移出堆叠再收纳。");
        }

        var member = desktop ? MoveFileIntoStack(root, stack, path) : new StackMember { Path = path };
        int index = known == null ? stack.Members.Count : stack.Members.IndexOf(known);
        if (known == null) stack.Members.Add(member);
        else stack.Members[index] = member;
        try { save(); }
        catch
        {
            if (known == null) stack.Members.Remove(member);
            else stack.Members[index] = known;
            if (desktop)
            {
                try { RestoreMember(root, stack, member); }
                catch (Exception ex) { throw new IOException($"保存失败，文件保留在 {member.Path}", ex); }
            }
            throw;
        }
        return true;
    }
}
