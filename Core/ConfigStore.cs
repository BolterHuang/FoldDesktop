using System.Text.Json;
using System.Text.Json.Serialization;

namespace FoldDesktop.Core;

public sealed class AppSettings
{
    public double BlurRadius { get; set; } = 20;
    public double BorderWidth { get; set; } = 1.5;
    public bool Autostart { get; set; }
    /// <summary>桌面右键菜单（静态动词）是否注册，默认开。</summary>
    public bool ShellMenu { get; set; } = true;
    /// <summary>展开态下打开堆内应用后，自动收起该堆。</summary>
    public bool AutoCollapseOnOpen { get; set; }
}

public sealed class StackMember
{
    /// <summary>"moved" = 文件实体已移入 store；"ref" = 仅登记启动路径。</summary>
    public string Kind { get; set; } = "ref";
    public string Path { get; set; } = "";
    public string? OriginalPath { get; set; }
    /// <summary>用户为失效项重新选择的启动文件。收纳与还原仍使用原来的 Path。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LaunchPath { get; set; }

    [JsonIgnore]
    public string OpenPath => string.IsNullOrWhiteSpace(LaunchPath) ? Path : LaunchPath;
}

public sealed class StackModel
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "堆叠";
    /// <summary>物理像素（虚拟屏绝对坐标）。</summary>
    public double X { get; set; }
    public double Y { get; set; }
    public string Monitor { get; set; } = "";
    public List<StackMember> Members { get; set; } = new();

    // 单堆独立外观：null = 跟随全局设置
    public double? BlurRadius { get; set; }
    public double? BorderWidth { get; set; }
    public string? BorderColor { get; set; }
}

public static class ConfigStore
{
    /// <summary>数据根目录：默认 %LOCALAPPDATA%\FoldDesktop，可用 FOLDDESKTOP_DATA 环境变量覆盖（便携/测试）。</summary>
    public static string Root =>
        Environment.GetEnvironmentVariable("FOLDDESKTOP_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FoldDesktop");

    private static readonly string SettingsPath = Path.Combine(Root, "settings.json");
    private static readonly string StacksPath = Path.Combine(Root, "stacks.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static AppSettings Settings { get; private set; } = new();
    public static List<StackModel> Stacks { get; } = new();

    /// <summary>配置变更广播（设置页或菜单改动后通知所有堆叠窗口刷新）。</summary>
    public static event Action? ConfigChanged;

    public static void RaiseChanged() => ConfigChanged?.Invoke();

    public static void Load()
    {
        Directory.CreateDirectory(Root);
        Settings = ReadJson<AppSettings>(SettingsPath) ?? new AppSettings();
        // 配置可能被手改成越界值：夹取后再用
        Settings.BlurRadius = Math.Clamp(Settings.BlurRadius, 0, 64);
        Settings.BorderWidth = Math.Clamp(Settings.BorderWidth, 0, 6);
        var stacks = ReadJson<List<StackModel>>(StacksPath);
        Stacks.Clear();
        if (stacks == null) return;
        foreach (var stack in stacks)
        {
            if (stack.BlurRadius is double radius) stack.BlurRadius = Math.Clamp(radius, 0, 64);
            if (stack.BorderWidth is double width) stack.BorderWidth = Math.Clamp(width, 0, 6);
            Stacks.Add(stack);
        }
    }

    private static T? ReadJson<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    public static void SaveSettings() => WriteJson(SettingsPath, Settings);

    public static void SaveStacks() => WriteJson(StacksPath, Stacks);

    public static StackModel CreateStack(string name, bool physicalCenter)
    {
        var stack = new StackModel { Name = name };
        if (physicalCenter)
        {
            var (x, y) = ScreenUtil.PhysicalCenterOfPrimary(cascade: Stacks.Count);
            stack.X = x;
            stack.Y = y;
            stack.Monitor = ScreenUtil.PrimaryDeviceName;
        }
        Stacks.Add(stack);
        RaiseChanged();
        return stack;
    }

    /// <summary>删除堆叠：先还原 moved 成员，全部成功才清 store 目录。
    /// 返回未还原数（>0 时文件保留在 store，调用方应把该路径告知用户）。</summary>
    public static int DeleteStack(StackModel stack)
    {
        int failed = StoreManager.RestoreAll(stack);
        if (failed == 0)
            StoreManager.DeleteStackStorage(stack.Id);
        Stacks.Remove(stack);
        SaveStacks();
        RaiseChanged();
        return failed;
    }

    public static StackModel? FindStack(string id) => Stacks.FirstOrDefault(s => s.Id == id);
}
