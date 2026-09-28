using System.Windows;
using FoldDesktop.Core;
using FoldDesktop.Tray;
using FoldDesktop.Windows;

namespace FoldDesktop;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private TrayIcon? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "FoldDesktop_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        ConfigStore.Load();
        if (ConfigStore.Stacks.Count == 0)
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
    }

    private void CreateStack()
    {
        var stack = ConfigStore.CreateStack($"堆叠 {ConfigStore.Stacks.Count + 1}", physicalCenter: true);
        ConfigStore.SaveStacks();
        StackWindow.ShowFor(stack);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        ConfigStore.SaveStacks();
        ConfigStore.SaveSettings();
        _singleInstanceMutex?.ReleaseMutex();
        base.OnExit(e);
    }
}
