using System.Windows;
using IDataObject = System.Windows.IDataObject;

namespace FoldDesktop.Core;

/// <summary>
/// 桌面系统虚拟图标（此电脑/回收站等）拖入识别：它们没有文件路径（无 CF_HDROP），
/// 只能从 FileNameW/文件名格式拿显示名，经白名单映射到 shell CLSID，
/// 以 "::{CLSID}" 形式登记为引用成员（explorer shell::{CLSID} 可启动）。
/// </summary>
public static class VirtualShellItems
{
    private static readonly Dictionary<string, string> KnownItems = new(StringComparer.OrdinalIgnoreCase)
    {
        ["此电脑"] = "{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
        ["这台电脑"] = "{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
        ["Computer"] = "{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
        ["This PC"] = "{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
        ["My Computer"] = "{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
        ["回收站"] = "{645FF040-5081-101B-9F08-00AA002F954E}",
        ["Recycle Bin"] = "{645FF040-5081-101B-9F08-00AA002F954E}",
        ["网络"] = "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}",
        ["Network"] = "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}",
        ["控制面板"] = "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}",
        ["Control Panel"] = "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}",
        ["库"] = "{031E4825-7B94-4dc3-B131-E946B25C4171}",
        ["Libraries"] = "{031E4825-7B94-4dc3-B131-E946B25C4171}",
    };

    public const string Prefix = "::"; // shellPath 形如 ::{CLSID}（clsid 本身含花括号）

    public static bool IsShellPath(string path) =>
        path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>从拖放数据识别系统虚拟项；识别成功返回 "::{CLSID}"。</summary>
    public static bool TryResolve(IDataObject data, out string shellPath)
    {
        shellPath = "";
        foreach (var format in new[] { "FileNameW", "FileName", DataFormats.UnicodeText })
        {
            try
            {
                if (!data.GetDataPresent(format)) continue;
                object? raw = data.GetData(format);
                foreach (var name in EnumerateNames(raw))
                {
                    var key = name.Trim();
                    if (KnownItems.TryGetValue(key, out var clsid))
                    {
                        shellPath = Prefix + clsid;
                        return true;
                    }
                }
            }
            catch
            {
                // 某格式读取失败：换下一个格式
            }
        }
        return false;
    }

    private static IEnumerable<string> EnumerateNames(object? raw) => raw switch
    {
        string s => new[] { s },
        string[] arr => arr,
        System.Collections.IEnumerable e => e.Cast<object>().OfType<string>(),
        _ => Enumerable.Empty<string>(),
    };

    /// <summary>虚拟项启动命令：explorer shell::{CLSID}。</summary>
    public static (string FileName, string Arguments) LaunchCommand(string shellPath) =>
        ("explorer.exe", $"shell:{shellPath}");

    /// <summary>虚拟项的显示名（按 CLSID 反查白名单）。</summary>
    public static string DisplayNameOf(string shellPath)
    {
        foreach (var (_, clsid) in KnownItems)
            if (string.Equals(shellPath, Prefix + clsid, StringComparison.OrdinalIgnoreCase))
                return KnownItems.First(kv => kv.Value == clsid).Key;
        return "系统项";
    }

    /// <summary>成员显示名：虚拟项用白名单名，其余取文件名（去扩展名）。</summary>
    public static string MemberDisplayName(string path) =>
        IsShellPath(path)
            ? DisplayNameOf(path)
            : Path.GetFileNameWithoutExtension(path);
}
