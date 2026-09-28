using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using FoldDesktop.Core;

namespace FoldDesktop.Windows;

public partial class StackWindow : Window
{
    private const double CollapsedW = 120;
    private const double CollapsedH = 132;
    private const double DragThresholdPx = 4;

    private static readonly Dictionary<string, StackWindow> Instances = new();

    private readonly StackModel _stack;
    private bool _expanded;
    private bool _pressed;
    private bool _dragged;
    private System.Drawing.Point _pressScreen;
    private bool _animating;

    private StackWindow(StackModel stack)
    {
        _stack = stack;
        InitializeComponent();

        Width = CollapsedW;
        Height = CollapsedH;

        ApplyAppearance();
        BuildStackMenu();
        HookEvents();
        RefreshView();

        SourceInitialized += (_, _) =>
        {
            var hwnd = GetHandle();
            // 点击不激活窗口：激活会把窗口抬到普通窗口之上，破坏「桌面层」层级
            long ex = NativeMethods.GetWindowLongEx(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            NativeMethods.SetWindowLongEx(hwnd, NativeMethods.GWL_EXSTYLE,
                new IntPtr(ex | NativeMethods.WS_EX_NOACTIVATE));
            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        };
        Closed += (_, _) =>
        {
            ConfigStore.ConfigChanged -= OnConfigChanged;
            Instances.Remove(_stack.Id);
        };
        ConfigStore.ConfigChanged += OnConfigChanged;
    }

    private const int WM_NCHITTEST = 0x0084;

    /// <summary>圆角矩形之外的透明像素穿透点击（WPF 默认整窗 HTCLIENT 会挡住下层）。</summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_NCHITTEST) return IntPtr.Zero;
        long packed = lParam.ToInt64();
        int sx = (short)(packed & 0xFFFF);
        int sy = (short)((packed >> 16) & 0xFFFF);
        var client = NativeMethods.ScreenToClientPx(hwnd, sx, sy);
        var rect = NativeMethods.GetWindowRectPhysical(hwnd);
        if (rect.W <= 0 || rect.H <= 0 || Width <= 0) return IntPtr.Zero;

        double scale = rect.W / Width;
        double r = 14 * scale;
        double hw = rect.W / 2, hh = rect.H / 2;
        double qx = Math.Abs(client.X - hw) - (hw - r);
        double qy = Math.Abs(client.Y - hh) - (hh - r);
        double dx = Math.Max(qx, 0), dy = Math.Max(qy, 0);
        if (Math.Sqrt(dx * dx + dy * dy) > r)
        {
            handled = true;
            return new IntPtr(-1); // HTTRANSPARENT
        }
        return IntPtr.Zero;
    }

    // ---------- 实例管理 ----------

    public static void ShowFor(StackModel stack)
    {
        if (Instances.TryGetValue(stack.Id, out var existing))
        {
            existing.Show();
            return;
        }
        var win = new StackWindow(stack);
        Instances[stack.Id] = win;
        // 先 Show 再定位：Show() 会按 WPF 内部 Left/Top（默认级联位）重设窗口，
        // Show 前的 SetWindowPos 会被覆盖；定位必须发生在 Show 之后（同一调用栈内，无闪烁）。
        win.Show();
        RestorePosition(win, stack);
        win.CaptureBackdrop(); // 定位完成后才截背景，否则截的是级联默认位置
        DesktopLayer.Attach(win.GetHandle());
    }

    public static void CloseFor(string stackId)
    {
        if (Instances.TryGetValue(stackId, out var win))
            win.Close();
    }

    private IntPtr GetHandle() => new WindowInteropHelper(this).Handle;

    private static void RestorePosition(StackWindow win, StackModel stack)
    {
        // 新建/导入的堆叠没有 monitor 记录 → 放主屏中心；其余按存档坐标恢复
        if (string.IsNullOrEmpty(stack.Monitor))
        {
            var (cx, cy) = ScreenUtil.PhysicalCenterOfPrimary(0);
            stack.X = cx;
            stack.Y = cy;
            stack.Monitor = ScreenUtil.PrimaryDeviceName;
        }
        NativeMethods.SetWindowPosPx(win.GetHandle(), stack.X, stack.Y);
        // Show 后再按物理像素夹取（坐标已换算为实际像素，避免 DIP/px 混用）
        win.ClampIntoWorkArea();
    }

    // ---------- 外观 ----------

    private void ApplyAppearance()
    {
        RootBorder.BorderThickness = new Thickness(ConfigStore.Settings.BorderWidth);
        double radius = ConfigStore.Settings.BlurRadius;
        if (radius <= 0)
        {
            BackdropImage.Effect = null;
        }
        else if (BackdropImage.Effect is BlurEffect blur)
        {
            blur.Radius = radius;
        }
        else
        {
            BackdropImage.Effect = new BlurEffect { Radius = radius };
        }
    }

    private void OnConfigChanged()
    {
        if (ConfigStore.FindStack(_stack.Id) == null)
        {
            Close();
            return;
        }
        ApplyAppearance();
        RefreshView();
        if (_expanded)
        {
            var (w, h) = ExpandedSize();
            Width = w;
            Height = h;
            ClampIntoWorkArea();
            CaptureBackdrop();
        }
    }

    // ---------- 视图刷新 ----------

    private void RefreshView()
    {
        NameText.Text = _stack.Name;
        ExpandedName.Text = _stack.Name;
        int n = _stack.Members.Count;
        CountText.Text = $"{n} 项";

        bool empty = n == 0;
        EmptySign.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Visibility = empty && !_expanded ? Visibility.Visible : Visibility.Collapsed;
        FanPlate.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;

        FanFront.Source = n > 0 ? IconCache.Get(_stack.Members[0].Path) : null;
        FanMid.Source = n > 1 ? IconCache.Get(_stack.Members[1].Path) : null;
        FanBack.Source = n > 2 ? IconCache.Get(_stack.Members[2].Path) : null;
        FanMid.Visibility = n >= 2 ? Visibility.Visible : Visibility.Collapsed;
        FanBack.Visibility = n >= 3 ? Visibility.Visible : Visibility.Collapsed;

        if (_expanded)
            BuildMemberPanel();
    }

    private void BuildMemberPanel()
    {
        MemberPanel.Children.Clear();
        foreach (var member in _stack.Members)
        {
            var item = new Grid
            {
                Width = 96,
                Height = 96,
                Margin = new Thickness(4),
                Tag = member,
                Cursor = Cursors.Hand,
            };
            item.ToolTip = member.Path;

            var icon = new Image
            {
                Width = 48,
                Height = 48,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 0, 0),
                Source = IconCache.Get(member.Path),
            };
            var name = new TextBlock
            {
                Text = Path.GetFileNameWithoutExtension(member.Path),
                FontSize = 11,
                Foreground = Brushes.White,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(4, 0, 4, 2),
                Effect = new DropShadowEffect { BlurRadius = 0, ShadowDepth = 1, Opacity = 0.85 },
            };
            item.Children.Add(icon);
            item.Children.Add(name);

            item.MouseLeftButtonUp += (_, e) =>
            {
                if (e.ClickCount == 2)
                {
                    e.Handled = true;
                    Launch(member);
                }
            };
            item.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                ShowMemberMenu(item, member);
            };
            MemberPanel.Children.Add(item);
        }
    }

    // ---------- 展开 / 收起 ----------

    private (double W, double H) ExpandedSize()
    {
        int n = _stack.Members.Count;
        if (n == 0) return (300, 160);
        int cols = Math.Min(4, n);
        int rows = (n + cols - 1) / cols;
        double w = 14 * 2 + cols * 104;
        double h = 14 + 38 + rows * 104 + 14;
        return (Math.Max(w, 240), h);
    }

    private void ToggleExpand()
    {
        if (_animating) return;
        if (_expanded) Collapse(); else Expand();
    }

    private void Expand()
    {
        _expanded = true;
        BuildMemberPanel();
        CollapsedView.Visibility = Visibility.Collapsed;
        ExpandedView.Visibility = Visibility.Visible;
        var (w, h) = ExpandedSize();
        AnimateSize(w, h);
    }

    private void Collapse()
    {
        if (!_expanded) return;
        _expanded = false;
        ExpandedView.Visibility = Visibility.Collapsed;
        CollapsedView.Visibility = Visibility.Visible;
        EmptyHint.Visibility = _stack.Members.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AnimateSize(CollapsedW, CollapsedH);
    }

    private void AnimateSize(double toW, double toH)
    {
        _animating = true;
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(200);

        var animW = new DoubleAnimation(toW, dur) { EasingFunction = ease };
        var animH = new DoubleAnimation(toH, dur) { EasingFunction = ease };
        animH.Completed += (_, _) =>
        {
            _animating = false;
            ClampIntoWorkArea();
            CaptureBackdrop();
            DesktopLayer.Attach(GetHandle());
        };
        BeginAnimation(WidthProperty, animW);
        BeginAnimation(HeightProperty, animH);
    }

    private void ClampIntoWorkArea()
    {
        var rect = NativeMethods.GetWindowRectPhysical(GetHandle());
        var (x, y) = ScreenUtil.ClampToWorkArea(rect.X, rect.Y, rect.W, rect.H);
        if (Math.Abs(x - rect.X) > 1 || Math.Abs(y - rect.Y) > 1)
            NativeMethods.SetWindowPosPx(GetHandle(), x, y);
    }

    // ---------- 鼠标：单击展开 / 拖动移动 ----------

    private void HookEvents()
    {
        RootBorder.DragOver += HandleDragOver;
        RootBorder.Drop += HandleDrop;
        CollapseButton.Click += (_, _) =>
        {
            if (!_animating) Collapse();
        };

        RootGrid.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (_animating) { e.Handled = true; return; }
            if (FindAncestor<Button>(e.OriginalSource as DependencyObject) != null) return;
            if (FindMember(e.OriginalSource as DependencyObject) != null) return;
            _pressed = true;
            _dragged = false;
            _pressScreen = System.Windows.Forms.Cursor.Position;
            RootGrid.CaptureMouse();
        };

        RootGrid.PreviewMouseMove += (_, e) =>
        {
            if (!_pressed || _dragged) return;
            var now = System.Windows.Forms.Cursor.Position;
            double dx = now.X - _pressScreen.X, dy = now.Y - _pressScreen.Y;
            if (Math.Sqrt(dx * dx + dy * dy) <= DragThresholdPx) return;
            _dragged = true;
            try { DragMove(); } catch { /* 按钮已释放等边界 */ }
            _pressed = false;
            _dragged = false;
            SavePosition();
            CaptureBackdrop();
        };

        RootGrid.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (FindMember(e.OriginalSource as DependencyObject) != null)
            {
                _pressed = false;
                return;
            }
            bool shouldToggle = _pressed && !_dragged;
            _pressed = false;
            RootGrid.ReleaseMouseCapture();
            if (shouldToggle)
                ToggleExpand();
        };
    }

    private void SavePosition()
    {
        var rect = NativeMethods.GetWindowRectPhysical(GetHandle());
        _stack.X = rect.X;
        _stack.Y = rect.Y;
        _stack.Monitor = ScreenUtil.DeviceNameAt(rect.X + rect.W / 2, rect.Y + rect.H / 2);
        ConfigStore.SaveStacks();
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private StackMember? FindMember(DependencyObject? current)
    {
        while (current != null && current != RootGrid)
        {
            if (current is FrameworkElement { Tag: StackMember member })
                return member;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    // ---------- 背景截屏模糊 ----------

    private void CaptureBackdrop()
    {
        try
        {
            if (ActualWidth < 10 || ActualHeight < 10) return;
            IntPtr hwnd = GetHandle();
            // 先隐藏自己再等一帧合成：否则截到的是窗口自身的像素，
            // 每次重截都会把半透明叠加再叠一层，背景越来越黑（反馈回路）
            NativeMethods.HideForCapture(hwnd);
            NativeMethods.FlushComposition();
            try
            {
                Point origin = BackdropHost.PointToScreen(new Point(0, 0));
                Point far = BackdropHost.PointToScreen(
                    new Point(BackdropHost.ActualWidth, BackdropHost.ActualHeight));
                int x = (int)origin.X, y = (int)origin.Y;
                int w = (int)Math.Ceiling(far.X - origin.X);
                int h = (int)Math.Ceiling(far.Y - origin.Y);
                if (w > 0 && h > 0)
                {
                    using var bmp = new System.Drawing.Bitmap(w, h);
                    using (var g = System.Drawing.Graphics.FromImage(bmp))
                        g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h));

                    using var ms = new MemoryStream();
                    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    ms.Position = 0;
                    var src = System.Windows.Media.Imaging.BitmapFrame.Create(
                        ms, System.Windows.Media.Imaging.BitmapCreateOptions.None,
                        System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                    src.Freeze();
                    BackdropImage.Source = src;
                }
            }
            finally
            {
                NativeMethods.ShowAfterCapture(hwnd);
            }
        }
        catch
        {
            // 桌面不可见（锁定/切换中）等：保留上一帧
            try { NativeMethods.ShowAfterCapture(GetHandle()); } catch { }
        }
    }

    // ---------- 菜单 ----------

    private void BuildStackMenu()
    {
        StackMenu.Items.Clear();
        StackMenu.Items.Add(MakeMenuItem("新建堆叠", (_, _) =>
        {
            var stack = ConfigStore.CreateStack($"堆叠 {ConfigStore.Stacks.Count + 1}", physicalCenter: true);
            ConfigStore.SaveStacks();
            ShowFor(stack);
        }));
        StackMenu.Items.Add(MakeMenuItem("重命名…", (_, _) =>
        {
            var name = PromptDialog.Show("重命名堆叠", _stack.Name, this);
            if (string.IsNullOrWhiteSpace(name)) return;
            _stack.Name = name.Trim();
            ConfigStore.SaveStacks();
            ConfigStore.RaiseChanged();
        }));
        var toggle = MakeMenuItem("展开", (_, _) => ToggleExpand());
        toggle.Tag = "toggle";
        StackMenu.Items.Add(toggle);
        StackMenu.Items.Add(new Separator());
        StackMenu.Items.Add(MakeMenuItem("删除堆叠…", (_, _) =>
        {
            var ret = MessageBox.Show(this,
                $"删除堆叠「{_stack.Name}」？\n其中已收纳的桌面文件将还原到原位置。",
                "删除堆叠", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ret != MessageBoxResult.Yes) return;
            string storeDir = StoreManager.StoreDir(ConfigStore.Root, _stack.Id);
            int failed = ConfigStore.DeleteStack(_stack);
            CloseFor(_stack.Id);
            if (failed > 0)
                MessageBox.Show(
                    $"有 {failed} 个文件未能还原到原位置，为避免数据丢失已保留在：\n{storeDir}",
                    "部分文件未还原", MessageBoxButton.OK, MessageBoxImage.Warning);
        }));
        StackMenu.Opened += (_, _) =>
        {
            foreach (var item in StackMenu.Items.OfType<MenuItem>())
                if (item.Tag as string == "toggle")
                    item.Header = _expanded ? "收起" : "展开";
        };
    }

    private static MenuItem MakeMenuItem(string header, RoutedEventHandler handler)
    {
        var item = new MenuItem { Header = header };
        item.Click += handler;
        return item;
    }

    private void ShowMemberMenu(FrameworkElement placementTarget, StackMember member)
    {
        var menu = new ContextMenu
        {
            Placement = PlacementMode.MousePoint,
            PlacementTarget = placementTarget,
        };
        menu.Items.Add(MakeMenuItem("打开", (_, _) => Launch(member)));
        menu.Items.Add(MakeMenuItem("移出堆叠", (_, _) =>
        {
            try { StoreManager.RestoreMember(ConfigStore.Root, _stack, member); }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"移出失败：{ex.Message}", "FoldDesktop",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _stack.Members.Remove(member);
            ConfigStore.SaveStacks();
            ConfigStore.RaiseChanged();
        }));
        menu.Items.Add(MakeMenuItem("打开文件所在位置", (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe",
                    $"/select,\"{member.Path}\"") { UseShellExecute = true });
            }
            catch { /* 路径已失效等 */ }
        }));
        menu.IsOpen = true;
    }

    private static void Launch(StackMember member)
    {
        try
        {
            Process.Start(new ProcessStartInfo(member.Path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"无法启动 {Path.GetFileName(member.Path)}：\n{ex.Message}",
                "FoldDesktop", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------- 拖放 ----------

    private void HandleDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        var files = (string[])e.Data.GetData(DataFormats.FileDrop)!;
        // 预览效果与终态一致：只有全部文件都会被移动时才提示 Move
        e.Effects = files.Length > 0 && files.All(StoreManager.IsOnDesktop)
            ? DragDropEffects.Move
            : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void HandleDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var files = (string[])e.Data.GetData(DataFormats.FileDrop)!;
        int moved = 0, referenced = 0;
        var errors = new List<string>();

        foreach (var file in files)
        {
            bool known = _stack.Members.Any(m =>
                string.Equals(m.Path, file, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.OriginalPath, file, StringComparison.OrdinalIgnoreCase));
            if (known) continue;

            if (StoreManager.IsOnDesktop(file))
            {
                try
                {
                    var member = StoreManager.MoveFileIntoStack(ConfigStore.Root, _stack, file);
                    if (member != null) { _stack.Members.Add(member); moved++; }
                }
                catch (Exception ex) { errors.Add($"{Path.GetFileName(file)}：{ex.Message}"); }
            }
            else
            {
                _stack.Members.Add(new StackMember { Kind = "ref", Path = file });
                referenced++;
            }
        }

        bool allMoved = moved > 0 && referenced == 0 && errors.Count == 0;
        if (allMoved)
        {
            try
            {
                // 告诉源（资源管理器）"移动已由目标完成"，避免它对已移走的源文件再删一遍
                e.Data.SetData("Performed DropEffect",
                    new MemoryStream(BitConverter.GetBytes((int)DragDropEffects.Move)));
                e.Effects = DragDropEffects.Move;
            }
            catch { e.Effects = DragDropEffects.Copy; }
        }
        else
        {
            e.Effects = DragDropEffects.Copy;
        }
        e.Handled = true;

        ConfigStore.SaveStacks();
        RefreshView();
        if (_expanded)
        {
            var (w, h) = ExpandedSize();
            Width = w;
            Height = h;
            ClampIntoWorkArea();
            CaptureBackdrop();
        }

        if (errors.Count > 0)
            MessageBox.Show(string.Join("\n", errors), "部分文件未能收纳",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
