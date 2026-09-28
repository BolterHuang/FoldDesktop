using System.Windows.Forms;

namespace FoldDesktop.Tray;

/// <summary>托盘图标与菜单：新建堆叠 / 设置 / 退出。</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;

    public event EventHandler? NewStackRequested;
    public event EventHandler? OpenSettingsRequested;

    public TrayIcon()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("新建堆叠", null, (_, _) => NewStackRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("设置…", null, (_, _) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) =>
            System.Windows.Application.Current?.Shutdown());

        _icon = new NotifyIcon
        {
            Text = "FoldDesktop 桌面堆叠",
            Icon = System.Drawing.SystemIcons.Application,
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
