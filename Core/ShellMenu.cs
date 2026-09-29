using Microsoft.Win32;

namespace FoldDesktop.Core;

/// <summary>
/// 桌面/文件夹空白处右键菜单：HKCU 静态动词，不装 COM 扩展、不需要管理员。
/// </summary>
public static class ShellMenu
{
    private const string NewStackKey = @"Software\Classes\Directory\Background\shell\FoldDesktopNewStack";
    private const string SettingsKey = @"Software\Classes\Directory\Background\shell\FoldDesktopSettings";

    public static bool IsRegistered()
    {
        using var k = Registry.CurrentUser.OpenSubKey(NewStackKey);
        return k != null;
    }

    /// <summary>按设置写入/删除右键菜单项（每次注册都刷新 exe 路径）。</summary>
    public static void Apply(bool enabled)
    {
        if (enabled) Register();
        else Unregister();
    }

    private static void Register()
    {
        string exe = Environment.ProcessPath ?? "";
        if (exe.Length == 0) return;

        using (var key = Registry.CurrentUser.CreateSubKey(NewStackKey))
        {
            key.SetValue("", "新建堆叠");
            key.SetValue("Icon", exe);
            using var cmd = key.CreateSubKey("command");
            cmd.SetValue("", $"\"{exe}\" --new-stack");
        }
        using (var key = Registry.CurrentUser.CreateSubKey(SettingsKey))
        {
            key.SetValue("", "FoldDesktop 设置");
            key.SetValue("Icon", exe);
            using var cmd = key.CreateSubKey("command");
            cmd.SetValue("", $"\"{exe}\"");
        }
    }

    private static void Unregister()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(NewStackKey); }
        catch { /* 键不存在等：忽略 */ }
        try { Registry.CurrentUser.DeleteSubKeyTree(SettingsKey); }
        catch { /* 键不存在等：忽略 */ }
    }
}
