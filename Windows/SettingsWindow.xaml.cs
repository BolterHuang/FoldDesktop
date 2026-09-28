using System.IO;
using System.Windows;
using System.Windows.Controls;
using FoldDesktop.Core;
using Microsoft.Win32;

namespace FoldDesktop.Windows;

public partial class SettingsWindow : Window
{
    private static SettingsWindow? _instance;
    private List<ScannedApp> _allApps = new();
    private bool _loadingUi = true;

    private SettingsWindow()
    {
        InitializeComponent();

        BlurSlider.Value = ConfigStore.Settings.BlurRadius;
        BorderSlider.Value = ConfigStore.Settings.BorderWidth;
        // _loadingUi 期间 ValueChanged 被跳过，这里直接补上初值文本
        BlurValueText.Text = $"{BlurSlider.Value:0} px";
        BorderValueText.Text = $"{BorderSlider.Value:0.#} px";
        AutostartCheck.IsChecked = IsAutostartEnabled();
        _loadingUi = false;

        NewStackBtn.Click += (_, _) => OnNewStack();
        RenameStackBtn.Click += (_, _) => OnRenameStack();
        DeleteStackBtn.Click += (_, _) => OnDeleteStack();

        _allApps = AppScanner.Scan();
        RefreshStackList();
        RefreshAppList();

        ConfigStore.ConfigChanged += OnConfigChanged;
        Closed += (_, _) =>
        {
            ConfigStore.ConfigChanged -= OnConfigChanged;
            _instance = null;
        };
    }

    public static void ShowSingleton()
    {
        if (_instance == null)
        {
            _instance = new SettingsWindow();
            _instance.Show();
        }
        else
        {
            _instance.Activate();
            _instance.WindowState = WindowState.Normal;
        }
    }

    private void OnConfigChanged() => Dispatcher.BeginInvoke(RefreshStackList);

    // ---------- 堆叠列表 ----------

    private StackModel? SelectedStack => StackList.SelectedItem as StackModel;

    private void RefreshStackList()
    {
        string? selectedId = SelectedStack?.Id;
        StackList.ItemsSource = null;
        StackList.ItemsSource = ConfigStore.Stacks;
        if (selectedId != null)
            StackList.SelectedItem = ConfigStore.Stacks.FirstOrDefault(s => s.Id == selectedId);
        RefreshMemberList();
    }

    private void RefreshMemberList()
    {
        var stack = SelectedStack;
        MemberList.Items.Clear();
        if (stack == null)
        {
            MemberHeader.Text = "成员";
            return;
        }
        MemberHeader.Text = $"「{stack.Name}」的成员（{stack.Members.Count}）";
        foreach (var member in stack.Members)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(new Image
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(0, 0, 10, 0),
                Source = IconCache.Get(member.Path),
            });
            panel.Children.Add(new TextBlock
            {
                Text = Path.GetFileNameWithoutExtension(member.Path),
                VerticalAlignment = VerticalAlignment.Center,
            });
            panel.Children.Add(new TextBlock
            {
                Text = member.Kind == "moved" ? "（已收纳）" : "（引用）",
                Foreground = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Colors.Gray),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
            });
            var item = new ListBoxItem { Content = panel, Tag = member, ToolTip = member.Path };
            MemberList.Items.Add(item);
        }
    }

    private void StackList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => RefreshMemberList();

    private void OnNewStack()
    {
        var stack = ConfigStore.CreateStack($"堆叠 {ConfigStore.Stacks.Count + 1}", physicalCenter: true);
        ConfigStore.SaveStacks();
        StackWindow.ShowFor(stack);
        RefreshStackList();
        StackList.SelectedItem = stack;
    }

    private void OnRenameStack()
    {
        var stack = SelectedStack;
        if (stack == null) return;
        var name = PromptDialog.Show("重命名堆叠", stack.Name, this);
        if (string.IsNullOrWhiteSpace(name)) return;
        stack.Name = name.Trim();
        ConfigStore.SaveStacks();
        ConfigStore.RaiseChanged();
    }

    private void OnDeleteStack()
    {
        var stack = SelectedStack;
        if (stack == null) return;
        var ret = MessageBox.Show(this,
            $"删除堆叠「{stack.Name}」？\n其中已收纳的桌面文件将还原到原位置。",
            "删除堆叠", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ret != MessageBoxResult.Yes) return;
        string storeDir = StoreManager.StoreDir(ConfigStore.Root, stack.Id);
        int failed = ConfigStore.DeleteStack(stack);
        RefreshStackList();
        if (failed > 0)
            MessageBox.Show(this,
                $"有 {failed} 个文件未能还原到原位置，为避免数据丢失已保留在：\n{storeDir}",
                "部分文件未还原", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // ---------- 成员移出 ----------

    private void RemoveMemberBtn_Click(object sender, RoutedEventArgs e)
    {
        var stack = SelectedStack;
        if (stack == null) return;
        var selected = MemberList.SelectedItems.OfType<ListBoxItem>().ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(this, "请先在成员列表中选中要移出的项。", "FoldDesktop",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        foreach (var item in selected)
        {
            var member = (StackMember)item.Tag;
            try { StoreManager.RestoreMember(ConfigStore.Root, stack, member); }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"移出 {Path.GetFileName(member.Path)} 失败：{ex.Message}",
                    "FoldDesktop", MessageBoxButton.OK, MessageBoxImage.Warning);
                continue;
            }
            stack.Members.Remove(member);
        }
        ConfigStore.SaveStacks();
        ConfigStore.RaiseChanged();
        RefreshMemberList();
    }

    // ---------- 添加应用 ----------

    private void RefreshAppList()
    {
        string q = SearchBox.Text.Trim();
        IEnumerable<ScannedApp> query = _allApps;
        if (q.Length > 0)
            query = query.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
        AppList.ItemsSource = query.ToList();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingUi) return;
        RefreshAppList();
    }

    private void BrowseBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择应用",
            Filter = "程序和快捷方式 (*.lnk;*.exe)|*.lnk;*.exe|所有文件 (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
        AddToSelectedStack(dlg.FileName);
    }

    private void AppList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (AppList.SelectedItem is ScannedApp app)
            AddToSelectedStack(app.Path);
    }

    private void AddAppBtn_Click(object sender, RoutedEventArgs e)
    {
        if (AppList.SelectedItem is ScannedApp app)
            AddToSelectedStack(app.Path);
        else
            MessageBox.Show(this, "请先在列表中选择一个应用。", "FoldDesktop",
                MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void AddToSelectedStack(string path)
    {
        var stack = SelectedStack;
        if (stack == null)
        {
            MessageBox.Show(this, "请先在左侧选择一个堆叠。", "FoldDesktop",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (stack.Members.Any(m =>
                string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.OriginalPath, path, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "该应用已在此堆叠中。", "FoldDesktop",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            if (StoreManager.IsOnDesktop(path))
            {
                var member = StoreManager.MoveFileIntoStack(ConfigStore.Root, stack, path);
                if (member != null) stack.Members.Add(member);
            }
            else
            {
                stack.Members.Add(new StackMember { Kind = "ref", Path = path });
            }
            ConfigStore.SaveStacks();
            ConfigStore.RaiseChanged();
            RefreshMemberList();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"添加失败：{ex.Message}", "FoldDesktop",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------- 外观滑块 ----------

    private void BlurSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingUi || BlurValueText == null) return;
        ConfigStore.Settings.BlurRadius = BlurSlider.Value;
        BlurValueText.Text = $"{BlurSlider.Value:0} px";
        ConfigStore.SaveSettings();
        ConfigStore.RaiseChanged();
    }

    private void BorderSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingUi || BorderValueText == null) return;
        ConfigStore.Settings.BorderWidth = BorderSlider.Value;
        BorderValueText.Text = $"{BorderSlider.Value:0.#} px";
        ConfigStore.SaveSettings();
        ConfigStore.RaiseChanged();
    }

    // ---------- 通用 ----------

    private static bool IsAutostartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Run");
        return key?.GetValue("FoldDesktop") != null;
    }

    private void AutostartCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run");
            if (AutostartCheck.IsChecked == true)
            {
                string exe = Environment.ProcessPath ?? "";
                if (exe.Length > 0)
                    key.SetValue("FoldDesktop", $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue("FoldDesktop", throwOnMissingValue: false);
            }
            ConfigStore.Settings.Autostart = AutostartCheck.IsChecked == true;
            ConfigStore.SaveSettings();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"设置开机自启失败：{ex.Message}", "FoldDesktop",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RestoreAllBtn_Click(object sender, RoutedEventArgs e)
    {
        int restored = 0, failed = 0;
        foreach (var stack in ConfigStore.Stacks)
        {
            foreach (var member in stack.Members.Where(m => m.Kind == "moved").ToList())
            {
                try
                {
                    StoreManager.RestoreMember(ConfigStore.Root, stack, member);
                    stack.Members.Remove(member);
                    restored++;
                }
                catch { failed++; }
            }
        }
        ConfigStore.SaveStacks();
        ConfigStore.RaiseChanged();
        RefreshStackList();
        RestoreStatus.Text = failed == 0
            ? $"已还原 {restored} 个文件。"
            : $"已还原 {restored} 个文件，{failed} 个失败（文件被占用或磁盘不可用）。";
    }
}
