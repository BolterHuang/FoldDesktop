using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FoldDesktop.Core;
using Microsoft.Win32;

namespace FoldDesktop.Windows;

public partial class SettingsWindow : Window
{
    private static SettingsWindow? _instance;
    private List<ScannedApp> _allApps = new();
    private bool _loadingUi = true;
    private bool _loadingStyle;
    private readonly System.Windows.Threading.DispatcherTimer _saveAppearance = new()
    {
        Interval = TimeSpan.FromMilliseconds(220)
    };
    private bool _settingsDirty, _stacksDirty;

    private static readonly string[] BorderColors =
        { "#FFFFFF", "#000000", "#0A84FF", "#34C759", "#FF9500", "#FF3B30", "#FFD60A", "#BF5AF2" };

    private SettingsWindow()
    {
        InitializeComponent();
        VersionText.Text = $"版本 {UpdateService.VersionLabel}";
        App.Updates.Changed += RefreshUpdateStatus;
        RefreshUpdateStatus();

        BlurSlider.Value = ConfigStore.Settings.BlurRadius;
        BorderSlider.Value = ConfigStore.Settings.BorderWidth;
        // _loadingUi 期间 ValueChanged 被跳过，这里直接补上初值文本
        BlurValueText.Text = $"{BlurSlider.Value:0} px";
        BorderValueText.Text = $"{BorderSlider.Value:0.#} px";
        AutostartCheck.IsChecked = IsAutostartEnabled();
        ShellMenuCheck.IsChecked = ConfigStore.Settings.ShellMenu;
        AutoCollapseCheck.IsChecked = ConfigStore.Settings.AutoCollapseOnOpen;
        _loadingUi = false;

        _saveAppearance.Tick += (_, _) => FlushAppearance();
        BuildColorRow();
        Loaded += async (_, _) =>
        {
            _allApps = await Task.Run(AppScanner.Scan);
            RefreshAppList();
        };
        RefreshStackList();
        RefreshAppList();

        SizeChanged += (_, _) => RebuildFrameGeometry();
        Loaded += (_, _) =>
        {
            RebuildFrameGeometry();
            // WPF CenterScreen 在 PMv2+透明窗上有 DPI 偏差：用物理像素自己居中
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var rect = NativeMethods.GetWindowRectPhysical(hwnd);
            var (x, y) = ScreenUtil.CenterInPrimaryPx(rect.W, rect.H);
            NativeMethods.SetWindowPosPx(hwnd, x, y);
        };
        ConfigStore.ConfigChanged += OnConfigChanged;
        Closed += (_, _) =>
        {
            App.Updates.Changed -= RefreshUpdateStatus;
            _download?.Cancel();
            ConfigStore.ConfigChanged -= OnConfigChanged;
            FlushAppearance();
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
            if (_instance.WindowState == WindowState.Minimized)
                _instance.WindowState = WindowState.Normal;
            _instance.Activate();
        }
    }

    private void OnConfigChanged() => Dispatcher.BeginInvoke(RefreshStackList);

    // ---------- chrome ----------

    private void RebuildFrameGeometry()
    {
        if (ActualWidth < 1 || ActualHeight < 1) return;
        var geom = Superellipse.Create(ActualWidth, ActualHeight, 16);
        ClipHost.Clip = geom;
        FramePath.Data = geom;
    }

    private void Titlebar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        try
        {
            DragMove();
        }
        catch
        {
            // 鼠标键已释放等边界
        }
    }

    private void MinBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageStacks == null) return; // InitializeComponent 过程中的早期事件
        PageStacks.Visibility = NavStacks.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageAppearance.Visibility = NavAppearance.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageGeneral.Visibility = NavGeneral.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- 堆叠列表 ----------

    private StackModel? SelectedStack => StackList.SelectedItem as StackModel;

    private void RefreshStackList()
    {
        // 两个页面共享同一视图的当前项。重命名或删除后按 ID 保留选择。
        string? id = SelectedStack?.Id;
        var selected = ConfigStore.Stacks.FirstOrDefault(s => s.Id == id) ?? ConfigStore.Stacks.FirstOrDefault();
        var view = new System.Windows.Data.ListCollectionView(ConfigStore.Stacks.ToList());
        view.MoveCurrentTo(selected);
        StackList.SelectionChanged -= StackList_SelectionChanged;
        try { StackList.ItemsSource = view; }
        finally { StackList.SelectionChanged += StackList_SelectionChanged; }
        RefreshMemberList();
        LoadStackStyleEditor();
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
            var icon = new Image { Width = 24, Height = 24, Margin = new Thickness(0, 0, 10, 0) };
            IconCache.Set(icon, member);
            panel.Children.Add(icon);
            panel.Children.Add(new TextBlock
            {
                Text = VirtualShellItems.MemberDisplayName(member.Path),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = System.Windows.Media.Brushes.White,
            });
            panel.Children.Add(new TextBlock
            {
                Text = member.Kind == "moved" ? "（已收纳）" : "（引用）",
                Foreground = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromArgb(0x99, 0x9E, 0x9E, 0xA3)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
            });
            var item = new ListBoxItem { Content = panel, Tag = member, ToolTip = member.Path };
            MemberList.Items.Add(item);
        }
    }

    private void StackList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshMemberList();
        LoadStackStyleEditor();
    }

    private void NewStackBtn_Click(object sender, RoutedEventArgs e) => OnNewStack();

    private void RenameStackBtn_Click(object sender, RoutedEventArgs e) => OnRenameStack();

    private void DeleteStackBtn_Click(object sender, RoutedEventArgs e) => OnDeleteStack();

    private void OnNewStack()
    {
        var stack = StackWindow.NewStackInteractive(this);
        if (stack == null) return;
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
            DereferenceLinks = false,
            Filter = "程序和快捷方式 (*.lnk;*.url;*.exe)|*.lnk;*.url;*.exe|所有文件 (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
        AddToSelectedStack(dlg.FileName);
    }

    private void AppList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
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
        try
        {
            if (!StoreManager.Add(ConfigStore.Root, stack, path, StoreManager.DesktopRoots(), ConfigStore.SaveStacks))
            {
                MessageBox.Show(this, "该应用已在此堆叠中。", "FoldDesktop",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _allApps.RemoveAll(a => a.Path == path && !Path.Exists(path));
            RefreshAppList();
            IconCache.Clear();
            ConfigStore.RaiseChanged();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"添加失败：{ex.Message}", "FoldDesktop",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------- 外观滑块 ----------

    // 每次拖动立即预览，仅合并磁盘写入。不要广播结构变更或重建成员图标。
    private void PreviewAppearance(StackModel? stack = null)
    {
        StackWindow.UpdateAppearance(stack);
        if (stack == null) _settingsDirty = true;
        else _stacksDirty = true;
        _saveAppearance.Stop();
        _saveAppearance.Start();
    }

    private void FlushAppearance()
    {
        _saveAppearance.Stop();
        if (_settingsDirty) ConfigStore.SaveSettings();
        if (_stacksDirty) ConfigStore.SaveStacks();
        _settingsDirty = _stacksDirty = false;
    }

    private void BlurSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingUi || BlurValueText == null) return;
        ConfigStore.Settings.BlurRadius = BlurSlider.Value;
        BlurValueText.Text = $"{BlurSlider.Value:0} px";
        if (SelectedStack is { BlurRadius: null }) SyncStackSlider(StackBlurSlider, StackBlurValueText, BlurSlider, BlurValueText);
        PreviewAppearance();
    }

    private void BorderSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingUi || BorderValueText == null) return;
        ConfigStore.Settings.BorderWidth = BorderSlider.Value;
        BorderValueText.Text = $"{BorderSlider.Value:0.#} px";
        if (SelectedStack is { BorderWidth: null }) SyncStackSlider(StackBorderSlider, StackBorderValueText, BorderSlider, BorderValueText);
        PreviewAppearance();
    }

    // ---------- 单堆独立外观 ----------

    private void SyncStackSlider(Slider slider, TextBlock label, Slider global, TextBlock globalLabel)
    {
        _loadingStyle = true;
        try
        {
            slider.Value = global.Value;
            label.Text = globalLabel.Text;
        }
        finally { _loadingStyle = false; }
    }

    private void BuildColorRow()
    {
        foreach (var hex in BorderColors)
        {
            var dot = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                Background = System.Windows.Media.Brushes.Transparent,
                Child = new System.Windows.Shapes.Ellipse
                {
                    Margin = new Thickness(2),
                    Fill = new System.Windows.Media.SolidColorBrush(
                        (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex))
                },
                BorderThickness = new Thickness(2),
                BorderBrush = System.Windows.Media.Brushes.Transparent,
                Tag = hex,
                ToolTip = hex,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 8, 0),
            };
            string color = hex;
            dot.MouseLeftButtonDown += (_, _) => ApplyBorderColor(color);
            ColorRow.Children.Add(dot);
        }
    }

    private void UpdateColorSelection(string? hex)
    {
        foreach (Border dot in ColorRow.Children)
            dot.BorderBrush = string.Equals(dot.Tag as string, hex, StringComparison.OrdinalIgnoreCase)
                ? System.Windows.Media.Brushes.White
                : System.Windows.Media.Brushes.Transparent;
    }

    private void LoadStackStyleEditor()
    {
        var stack = SelectedStack;
        _loadingStyle = true;
        try
        {
            StyleStackPicker.Visibility = StackFollowCheck.Visibility = StackStylePanel.Visibility =
                stack == null ? Visibility.Collapsed : Visibility.Visible;
            EmptyStylePanel.Visibility = stack == null ? Visibility.Visible : Visibility.Collapsed;
            if (stack == null) return;
            StackFollowCheck.IsChecked = stack.BlurRadius is null && stack.BorderWidth is null
                                        && string.IsNullOrEmpty(stack.BorderColor);
            double blur = stack.BlurRadius ?? ConfigStore.Settings.BlurRadius;
            double bw = stack.BorderWidth ?? ConfigStore.Settings.BorderWidth;
            StackBlurSlider.Value = blur;
            StackBorderSlider.Value = bw;
            StackBlurValueText.Text = $"{blur:0} px";
            StackBorderValueText.Text = $"{bw:0.#} px";
            UpdateColorSelection(stack.BorderColor ?? "#FFFFFF");
        }
        finally
        {
            _loadingStyle = false;
        }
    }

    private void StackFollowCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingStyle) return;
        var stack = SelectedStack;
        if (stack == null) return;
        if (StackFollowCheck.IsChecked == true)
        {
            stack.BlurRadius = null;
            stack.BorderWidth = null;
            stack.BorderColor = null;
        }
        else
            SetIndependentStyle(stack);
        LoadStackStyleEditor();
        PreviewAppearance(stack);
    }

    private void SetIndependentStyle(StackModel stack)
    {
        // 从当前外观起步，保留默认描边的透明度。直接拖动也能切换到独立模式。
        stack.BlurRadius ??= ConfigStore.Settings.BlurRadius;
        stack.BorderWidth ??= ConfigStore.Settings.BorderWidth;
        _loadingStyle = true;
        try { StackFollowCheck.IsChecked = false; }
        finally { _loadingStyle = false; }
    }

    private void StackBlurSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingStyle || StackBlurValueText == null) return;
        var stack = SelectedStack;
        if (stack == null) return;
        SetIndependentStyle(stack);
        stack.BlurRadius = StackBlurSlider.Value;
        StackBlurValueText.Text = $"{StackBlurSlider.Value:0} px";
        PreviewAppearance(stack);
    }

    private void StackBorderSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingStyle || StackBorderValueText == null) return;
        var stack = SelectedStack;
        if (stack == null) return;
        SetIndependentStyle(stack);
        stack.BorderWidth = StackBorderSlider.Value;
        StackBorderValueText.Text = $"{StackBorderSlider.Value:0.#} px";
        PreviewAppearance(stack);
    }

    private void ApplyBorderColor(string hex)
    {
        var stack = SelectedStack;
        if (stack == null) return;
        SetIndependentStyle(stack);
        stack.BorderColor = hex;
        PreviewAppearance(stack);
        UpdateColorSelection(hex);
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
                    key.SetValue("FoldDesktop", $"\"{exe}\" --silent");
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

    private void ShellMenuCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        ConfigStore.Settings.ShellMenu = ShellMenuCheck.IsChecked == true;
        ConfigStore.SaveSettings();
        try
        {
            ShellMenu.Apply(ConfigStore.Settings.ShellMenu);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"设置右键菜单失败：{ex.Message}", "FoldDesktop",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AutoCollapseCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        ConfigStore.Settings.AutoCollapseOnOpen = AutoCollapseCheck.IsChecked == true;
        ConfigStore.SaveSettings();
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
