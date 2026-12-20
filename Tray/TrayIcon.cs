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
            Icon = LoadAppIcon(),
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
        };
    }

    private static System.Drawing.Icon LoadAppIcon()
    {
        try
        {
            var info = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/app.ico"));
            if (info != null)
            {
                using var stream = info.Stream;
                return new System.Drawing.Icon(stream);
            }
        }
        catch
        {
            // 资源缺失：回退系统图标
        }
        return System.Drawing.SystemIcons.Application;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        var icon = _icon.Icon;
        _icon.Dispose();
        if (icon != null && !ReferenceEquals(icon, System.Drawing.SystemIcons.Application))
            icon.Dispose();
    }
}
