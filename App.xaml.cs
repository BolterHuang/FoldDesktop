using System.Windows;
using FoldDesktop.Core;
using FoldDesktop.Tray;
using FoldDesktop.Windows;

namespace FoldDesktop;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private bool _primaryInstance;
    private TrayIcon? _tray;
    private EventWaitHandle? _evOpenSettings;
    private EventWaitHandle? _evNewStack;
    private volatile bool _ipcRunning;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool silent = e.Args.Contains("--silent");
        bool newStack = e.Args.Contains("--new-stack");

        _singleInstanceMutex = new Mutex(true, "FoldDesktop_SingleInstance", out bool createdNew);
        _primaryInstance = createdNew;

        if (!createdNew)
        {
            // 次实例：把请求转给主实例后立刻退出，不读不写任何配置
            if (!silent)
            {
                if (newStack) Ipc.Signal(Ipc.NewStackEvent);
                else Ipc.Signal(Ipc.OpenSettingsEvent);
            }
            Shutdown();
            return;
        }

        // 主实例：先建事件再加载，缩短转发丢失窗口
        _evOpenSettings = Ipc.Create(Ipc.OpenSettingsEvent);
        _evNewStack = Ipc.Create(Ipc.NewStackEvent);
        StartIpcListener();

        ConfigStore.Load();
        ShellMenu.Apply(ConfigStore.Settings.ShellMenu);
        if (ConfigStore.Stacks.Count == 0 && !newStack)
        {
            // 首次运行：给一个默认堆叠，避免只有托盘图标无从下手
            ConfigStore.CreateStack("堆叠 1", physicalCenter: true);
            ConfigStore.SaveStacks();
        }

        foreach (var stack in ConfigStore.Stacks)
            StackWindow.ShowFor(stack);

        _tray = new TrayIcon();
        _tray.NewStackRequested += (_, _) => CreateStack();
        _tray.OpenSettingsRequested += (_, _) => SettingsWindow.ShowSingleton();

        // 启动行为：--silent（开机自启）静默驻留；--new-stack 建堆叠；默认打开设置
        if (newStack) CreateStack();
        else if (!silent) SettingsWindow.ShowSingleton();
    }

    private void StartIpcListener()
    {
        _ipcRunning = true;
        var thread = new Thread(() =>
        {
            while (_ipcRunning)
            {
                int idx = WaitHandle.WaitAny(
                    new[] { _evOpenSettings!, _evNewStack! }, TimeSpan.FromMilliseconds(400));
                if (idx == 0)
                    Dispatcher.BeginInvoke(() => SettingsWindow.ShowSingleton());
                else if (idx == 1)
                    Dispatcher.BeginInvoke(CreateStack);
            }
        })
        { IsBackground = true };
        thread.Start();
    }

    private void CreateStack()
    {
        var stack = ConfigStore.CreateStack($"堆叠 {ConfigStore.Stacks.Count + 1}", physicalCenter: true);
        ConfigStore.SaveStacks();
        StackWindow.ShowFor(stack);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_primaryInstance)
        {
            _ipcRunning = false;
            _tray?.Dispose();
            ConfigStore.SaveStacks();
            ConfigStore.SaveSettings();
            _singleInstanceMutex?.ReleaseMutex();
        }
        base.OnExit(e);
    }
}
