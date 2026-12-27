using System.Diagnostics;
using System.Windows;
using FoldDesktop.Core;

namespace FoldDesktop.Windows;

public partial class SettingsWindow
{
    private CancellationTokenSource? _download;
    private int _percent;

    private void RefreshUpdateStatus()
    {
        var updates = App.Updates;
        bool downloading = _download != null;
        CheckUpdateBtn.IsEnabled = !updates.IsChecking && !downloading;
        CheckUpdateBtn.Content = updates.IsChecking ? "检查中…" : "检查更新";
        NewVersionBtn.Visibility = DownloadUpdateBtn.Visibility =
            downloading || updates.Available != null ? Visibility.Visible : Visibility.Collapsed;
        var label = updates.Available?.Installer == null ? "查看发布页" : "下载更新";
        NewVersionBtn.Content = downloading ? $"下载中 {_percent}%" : "有新版本";
        NewVersionBtn.ToolTip = downloading ? "点击取消下载" : $"{label} v{updates.Available?.Version}";
        DownloadUpdateBtn.Content = downloading ? "取消下载" : label;
        UpdateStatus.Text = downloading
            ? $"正在下载安装包 · {_percent}%"
            : $"当前版本 {UpdateService.VersionLabel}  ·  {updates.Status}";
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await App.Updates.CheckAsync();

    private async void DownloadUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_download != null)
        {
            _download.Cancel();
            return;
        }
        if (App.Updates.Available is not { } update) return;
        if (update.Installer is not { } installer)
        {
            OpenReleasePage();
            return;
        }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = $"下载 FoldDesktop v{update.Version}",
            FileName = installer.Name,
            Filter = "安装程序 (*.exe)|*.exe",
            DefaultExt = ".exe",
        };
        if (dialog.ShowDialog(this) != true) return;

        using var running = new CancellationTokenSource();
        _download = running;
        _percent = 0;
        RefreshUpdateStatus();
        var progress = new Progress<int>(percent =>
        {
            if (_download != running) return;
            _percent = percent;
            RefreshUpdateStatus();
        });
        try
        {
            await App.Updates.Client.DownloadAsync(installer, dialog.FileName, progress, running.Token);
        }
        catch (OperationCanceledException) when (running.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            if (running.IsCancellationRequested) return;
            string reason = ex is InvalidDataException ? "安装包校验失败，已丢弃下载内容。" : "下载失败，请检查网络和保存位置。";
            if (MessageBox.Show(this, reason + "\n是否前往 GitHub 发布页？", "软件更新",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes) OpenReleasePage();
            return;
        }
        finally
        {
            _download = null;
            RefreshUpdateStatus();
        }

        if (running.IsCancellationRequested) return;
        if (MessageBox.Show(this, $"FoldDesktop v{update.Version} 已下载并通过校验。\n{dialog.FileName}\n\n打开所在文件夹以运行安装程序？",
            "下载完成", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
        {
            try { Process.Start("explorer.exe", $"/select,\"{dialog.FileName}\"")?.Dispose(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法打开文件夹"); }
        }
    }

    private void OpenReleasePage()
    {
        try { Process.Start(new ProcessStartInfo(UpdateClient.ReleasePage) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法打开发布页"); }
    }
}
