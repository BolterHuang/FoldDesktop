using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows.Threading;

namespace FoldDesktop.Core;

/// <summary>随主实例驻留。设置窗口可随时关闭、重开，检查结果由主实例保留。</summary>
internal sealed class UpdateService : IDisposable
{
    public static readonly Version CurrentVersion = typeof(UpdateService).Assembly.GetName().Version!;
    // 测试版标识仅用于显示，检查更新时仍按数字版本比较。
    public static readonly string VersionLabel = $"v{CurrentVersion.ToString(3)}" +
        (typeof(UpdateService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.EndsWith("-beta", StringComparison.OrdinalIgnoreCase) == true ? " 测试版" : "");
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromHours(6) };
    private readonly CancellationTokenSource _shutdown = new();
    private readonly HttpClient _http = new() { MaxResponseContentBufferSize = 2 * 1024 * 1024 };
    public UpdateClient Client { get; }
    public bool IsChecking { get; private set; }
    public UpdateInfo? Available { get; private set; }
    public string Status { get; private set; } = "启动时自动检查更新";
    public event Action? Changed;

    public UpdateService()
    {
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"FoldDesktop/{CurrentVersion.ToString(3)}");
        Client = new UpdateClient(_http);
        _timer.Tick += (_, _) => _ = CheckAsync();
    }

    public void Start()
    {
        _timer.Start();
        _ = CheckAsync();
    }

    public async Task CheckAsync()
    {
        if (IsChecking || _shutdown.IsCancellationRequested) return;
        IsChecking = true;
        Status = "正在检查更新…";
        Changed?.Invoke();
        try
        {
            Available = await Client.CheckAsync(CurrentVersion, _shutdown.Token);
            Status = Available == null ? "已是最新版本" : $"发现新版本 v{Available.Version}";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
            or IOException or InvalidDataException or JsonException)
        {
            // 临时断网时保留上次查到的新版本，自动检查不弹窗。
            Status = "检查失败，请稍后重试";
        }
        finally
        {
            IsChecking = false;
            Changed?.Invoke();
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _shutdown.Cancel();
        _shutdown.Dispose();
        _http.Dispose();
    }
}
