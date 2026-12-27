using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FoldDesktop.Core;

/// <summary>优先让 Shell 处理原始快捷方式，保留参数、应用标识及 URL 协议。</summary>
public static class ShortcutResolver
{
    private static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;
    private sealed record InstalledApp(string Name, string Target);
    private static readonly Lazy<List<InstalledApp>> Installed = new(ReadInstalledApps);

    // 旧版本保存了公用桌面引用。文件被更新程序移除后，用 Windows 显示名查找唯一的已安装应用。
    public static string Resolve(string path) => Resolve(path, out _);

    private static string Resolve(string path, out string? missingTarget)
    {
        missingTarget = null;
        if (!Same.Equals(Path.GetExtension(path), ".lnk")) return path;
        string? oldTarget = null;
        if (File.Exists(path))
        {
            var link = ReadLink(path);
            if (link == null || !Path.IsPathFullyQualified(link.Value.Target) ||
                !Same.Equals(Path.GetExtension(link.Value.Target), ".exe") ||
                File.Exists(link.Value.Target) || link.Value.Target.StartsWith(@"\\") ||
                !string.IsNullOrEmpty(link.Value.Arguments)) return path;
            oldTarget = link.Value.Target;
        }
        else if (!StoreManager.IsOnDesktop(path)) return path;

        string name = Path.GetFileNameWithoutExtension(path);
        var candidates = Installed.Value.Where(a => Same.Equals(a.Name, name) ||
            (oldTarget != null && SameProduct(oldTarget, a.Target)))
            .Select(a => a.Target).Distinct(Same).Where(File.Exists).Take(2).ToArray();
        if (candidates.Length != 1)
        {
            missingTarget = oldTarget;
            return path;
        }
        string target = candidates[0];

        // 首选对应的开始菜单 .lnk，保留应用的启动选项和图标（文件名可能已本地化）。
        foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
        {
            string root = Environment.GetFolderPath(folder);
            if (string.IsNullOrEmpty(root)) continue;
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
                foreach (string candidate in Directory.EnumerateFiles(root, "*.lnk", options))
                {
                    var stem = Path.GetFileNameWithoutExtension(candidate);
                    if ((Same.Equals(stem, name) || Same.Equals(stem, Path.GetFileNameWithoutExtension(target))) &&
                        Same.Equals(ReadLink(candidate)?.Target, target)) return candidate;
                }
            }
            catch (IOException) { }
        }
        return target;
    }

    private static bool SameProduct(string oldPath, string target)
    {
        // 只匹配同一个安装目录下更新了版本号的程序，不用全盘同名 exe 猜测目标。
        if (!Same.Equals(Path.GetFileName(oldPath), Path.GetFileName(target))) return false;
        string? versionFolder = Path.GetDirectoryName(oldPath);
        if (versionFolder == null || !Version.TryParse(Path.GetFileName(versionFolder), out _)) return false;
        string? parent = Path.GetDirectoryName(versionFolder);
        return parent != null && !Path.EndsInDirectorySeparator(parent)
            && target.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    internal static (string Target, string Arguments, string IconLocation)? ReadLink(string path, bool readIcon = false)
    {
        object? shell = null, link = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!);
            link = ((dynamic)shell!).CreateShortcut(path);
            return (Environment.ExpandEnvironmentVariables((string)((dynamic)link).TargetPath),
                (string)((dynamic)link).Arguments, readIcon ? (string)((dynamic)link).IconLocation : "");
        }
        catch { return null; }
        finally { Release(link); Release(shell); }
    }

    private static List<InstalledApp> ReadInstalledApps()
    {
        var result = new List<InstalledApp>();
        object? shell = null, folder = null, items = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!);
            folder = ((dynamic)shell!).Namespace("shell:AppsFolder");
            items = ((dynamic)folder!).Items();
            foreach (dynamic item in (dynamic)items)
            {
                try
                {
                    if (item.ExtendedProperty("System.Link.TargetParsingPath") is string target &&
                        Path.IsPathFullyQualified(target) && Same.Equals(Path.GetExtension(target), ".exe"))
                        result.Add(new InstalledApp(item.Name, target));
                }
                catch (COMException) { }
                finally { Release(item); }
            }
        }
        catch { /* Shell 目录未就绪时仍使用原始快捷方式。 */ }
        finally { Release(items); Release(folder); Release(shell); }
        return result;
    }

    private static void Release(object? obj)
    {
        if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
    }

    public static ProcessStartInfo StartInfo(string path)
    {
        if (VirtualShellItems.IsShellPath(path))
        {
            var (exe, args) = VirtualShellItems.LaunchCommand(path);
            return new ProcessStartInfo(exe, args) { UseShellExecute = true };
        }
        string file = Resolve(path, out var missingTarget);
        if (missingTarget != null)
            throw new FileNotFoundException($"快捷方式指向的程序不存在。\n{missingTarget}\n可右键选择「重新指定启动文件…」。");
        if (!Path.Exists(file))
            throw new FileNotFoundException($"找不到原文件。\n{path}\n可右键选择「重新指定启动文件…」。");
        return new ProcessStartInfo(file)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(file) ?? ""
        };
    }
}
