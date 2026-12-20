namespace FoldDesktop.Core;

public sealed record ScannedApp(string Name, string Path);

/// <summary>扫描用户/公共开始菜单与桌面的快捷方式，供设置页添加应用。</summary>
public static class AppScanner
{
    public static List<ScannedApp> Scan()
    {
        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Windows\Start Menu\Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Microsoft\Windows\Start Menu\Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        };

        var result = new Dictionary<string, ScannedApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var file in EnumerateShortcuts(root))
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    result.TryAdd(file, new ScannedApp(name, file));
                }
            }
            catch (IOException) { /* 扫描期间目录可能已移动。 */ }
            catch (UnauthorizedAccessException) { }
        }
        return result.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static IEnumerable<string> EnumerateShortcuts(string root)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
        };
        foreach (var file in Directory.EnumerateFiles(root, "*.lnk", options))
            yield return file;
        foreach (var file in Directory.EnumerateFiles(root, "*.exe", options))
            yield return file;
    }
}
