using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using FoldDesktop.Core;

namespace FoldDesktop.Windows;

public partial class StackWindow : Window
{
    private const double CollapsedW = 84;
    private const double CollapsedH = 96;
    private const double DragThresholdPx = 4;

    private static readonly Dictionary<string, StackWindow> Instances = new();

    private readonly StackModel _stack;
    private static StackWindow? _active;
    private static System.Windows.Threading.DispatcherTimer? _desktopTimer;
    private readonly StackWindow? _anchor;
    private StackWindow? _panel;
    private bool IsPanel => _anchor != null;
    private bool IsExpanded => _active == (_anchor ?? this);
    private bool _closed;
    private int _backdropVersion;
    private LiveBackdrop? _liveBackdrop;
    private bool _useWallpaper;
    private double _blurRadius;
    private string? _strokeColor;
    private Rect _wallpaperBounds = Rect.Empty;
    private bool _pressed;
    private bool _dragged;
    private System.Drawing.Point _pressScreen;
    private (int X, int Y) _dragOriginWin;
    private Geometry? _frameGeometry;

    private StackWindow(StackModel stack, StackWindow? anchor = null)
    {
        _anchor = anchor;
        _stack = stack;
        InitializeComponent();

        Width = CollapsedW;
        Height = CollapsedH;
        if (IsPanel)
        {
            Title = "FoldDesktop Panel";
            CollapsedView.Visibility = Visibility.Collapsed;
            ExpandedView.Visibility = Visibility.Visible;
        }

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
        RootGrid.SizeChanged += (_, _) => RebuildFrameGeometry();
        Scene.IsVisibleChanged += (_, _) =>
        {
            if (!Scene.IsVisible) _liveBackdrop?.Hide();
        };
        if (IsPanel)
        {
            // 与展开、收起时内容层的 WPF 淡入淡出同步。
            System.ComponentModel.DependencyPropertyDescriptor.FromProperty(OpacityProperty, typeof(Grid))
                .AddValueChanged(RootGrid, OnPanelOpacityChanged);
        }
        Closed += (_, _) =>
        {
            _closed = true;
            _liveBackdrop?.Dispose();
            _liveBackdrop = null;
            if (IsPanel)
            {
                System.ComponentModel.DependencyPropertyDescriptor.FromProperty(OpacityProperty, typeof(Grid))
                    .RemoveValueChanged(RootGrid, OnPanelOpacityChanged);
                _compositor?.Dispose();
                return;
            }
            ConfigStore.ConfigChanged -= OnConfigChanged;
            if (IsExpanded) Collapse();
            FinishMotion();
            _hideIdleWindows?.Stop();
            if (_panel is { _closed: false }) _panel.Close();
            Instances.Remove(_stack.Id);
            if (Instances.Count == 0) _desktopTimer?.Stop();
        };
        if (!IsPanel) ConfigStore.ConfigChanged += OnConfigChanged;
    }

    private const int WM_NCHITTEST = 0x0084;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const int WM_WINDOWPOSCHANGED = 0x0047;

    /// <summary>窗格随尺寸变化重建超椭圆裁剪与描边。</summary>
    private void RebuildFrameGeometry()
    {
        double w = RootGrid.ActualWidth, h = RootGrid.ActualHeight;
        if (w < 1 || h < 1) return;
        var geom = Superellipse.Create(w, h, Superellipse.RadiusFor(w, h));
        ClipHost.Clip = geom;
        FramePath.Data = geom;
        _frameGeometry = geom;
    }

    /// <summary>超椭圆轮廓之外的透明像素穿透点击（WPF 默认整窗 HTCLIENT 会挡住下层）。</summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(3); // MA_NOACTIVATE：保留鼠标消息，不激活堆或面板
        }
        if (msg == WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero)
            DesktopLayer.PreventRaise(lParam);
        if (msg == WM_WINDOWPOSCHANGED && lParam != IntPtr.Zero)
        {
            if (DesktopLayer.OrderChanged(lParam)) QueueOrderCheck();
            if (_liveBackdrop != null && Scene.IsVisible && _blurRadius > 0)
                SyncBackdrop();
        }
        if (msg == NativeMethods.WM_INPUT && IsPanel && IsExpanded &&
            NativeMethods.TryGetMouseDown(lParam, out var pt))
        {
            var root = NativeMethods.RootWindowAt(pt.X, pt.Y);
            if (!NativeMethods.IsOwnProcess(root) && NativeMethods.WindowClassName(root) is "Progman" or "WorkerW")
                Collapse();
        }
        if (msg == 0x007E || (msg == 0x001A && wParam.ToInt64() is 47 or 20))
        {
            DesktopLayer.Invalidate();
            BackdropCapture.Invalidate();
            QueueDesktopRefresh();
        }
        if (msg != WM_NCHITTEST) return IntPtr.Zero;
        if (IsPanel && !IsExpanded)
        {
            handled = true;
            return new IntPtr(-1);
        }
        long packed = lParam.ToInt64();
        int sx = (short)(packed & 0xFFFF);
        int sy = (short)((packed >> 16) & 0xFFFF);
        var client = NativeMethods.ScreenToClientPx(hwnd, sx, sy);
        var rect = NativeMethods.GetWindowRectPhysical(hwnd);
        if (rect.W <= 0 || rect.H <= 0 || Width <= 0) return IntPtr.Zero;

        // 物理像素客户区坐标 → WPF DIP（几何按 DIP 构建）
        double scale = rect.W / Width;
        var dip = new Point(client.X / scale - RootGrid.Margin.Left, client.Y / scale - RootGrid.Margin.Top);
        bool inside = _frameGeometry == null
            ? dip.X >= 0 && dip.Y >= 0 && dip.X <= RootGrid.ActualWidth && dip.Y <= RootGrid.ActualHeight
            : _frameGeometry.FillContains(dip);
        if (!inside)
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
        ResolveOverlapOnShow(win);
        var placed = win.BoundsPx();
        if (ScreenUtil.DeviceNameAt(stack.X, stack.Y) == stack.Monitor &&
            (Math.Abs(placed.X - stack.X) > 1 || Math.Abs(placed.Y - stack.Y) > 1))
            win.SavePosition();
        DesktopLayer.Attach(win.GetHandle());
        win.SyncBackdrop();
        if (Instances.Count <= 12 && stack.Members.Count is > 0 and <= 32)
            win.Dispatcher.InvokeAsync(win.PrepareExpansion, System.Windows.Threading.DispatcherPriority.SystemIdle);
        if (_desktopTimer == null)
        {
            _desktopTimer = new System.Windows.Threading.DispatcherTimer(
                System.Windows.Threading.DispatcherPriority.Background)
            { Interval = TimeSpan.FromMilliseconds(1200) };
            _desktopTimer.Tick += (_, _) => CheckDesktop();
        }
        _desktopTimer.Start();
    }

    private static bool _refreshQueued;
    private void QueueDesktopRefresh()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            _refreshQueued = false;
            CheckDesktop(refresh: true);
        }));
    }

    private static bool _orderCheckQueued;
    private void QueueOrderCheck()
    {
        if (_orderCheckQueued || _closed) return;
        _orderCheckQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            try { CheckWindowOrder(); }
            finally { _orderCheckQueued = false; }
        }, System.Windows.Threading.DispatcherPriority.Render);
    }

    private static void CheckWindowOrder()
    {
        if (Instances.Count == 0) return;
        var handles = new List<IntPtr>(Instances.Count * 2);
        void AddWindow(StackWindow window)
        {
            handles.Add(window.GetHandle());
            if (window._liveBackdrop != null) handles.Add(window._liveBackdrop.Handle);
        }
        foreach (var win in Instances.Values)
        {
            if (win._closed) continue;
            AddWindow(win);
            // 预热、展开、收回的面板共用同一窗口，隐藏时也可能夹在堆之间。
            if (win._panel is { _closed: false } panel) AddWindow(panel);
        }
        DesktopLayer.EnsureOrder(DesktopLayer.GetIconHost(), handles);
        foreach (var win in Instances.Values)
        {
            win._liveBackdrop?.EnsureBehind(win.GetHandle());
            if (win._panel is { _closed: false } panel)
                panel._liveBackdrop?.EnsureBehind(panel.GetHandle());
        }
    }

    private static void CheckDesktop(bool refresh = false)
    {
        foreach (var win in Instances.Values.ToArray())
        {
            if (refresh) win.FinishMotion();
            if (win._preparePending && !win._pressed)
                win.Dispatcher.InvokeAsync(win.PrepareExpansion, System.Windows.Threading.DispatcherPriority.SystemIdle);
            win.RecoverWindow(refresh);
            if (win.IsExpanded) win._panel?.RecoverWindow(refresh);
        }
        if (refresh) _active?.PositionPanel();
        CheckWindowOrder();
    }

    private void RecoverWindow(bool refresh)
    {
        if (_closed || _pressed) return;
        var hwnd = GetHandle();
        if (hwnd == IntPtr.Zero) return;
        bool hidden = !NativeMethods.IsWindowVisible(hwnd);
        if (hidden) NativeMethods.RestoreWithoutActivation(hwnd);
        if (refresh || hidden)
        {
            if (!IsPanel)
            {
                NativeMethods.SetWindowPosPx(hwnd, _stack.X, _stack.Y);
                ClampIntoWorkArea();
                ResolveOverlapOnShow(this);
            }
            if (refresh) _wallpaperBounds = Rect.Empty;
            SyncBackdrop();
        }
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

    internal static void UpdateAppearance(StackModel? target)
    {
        if (target != null)
        {
            if (Instances.TryGetValue(target.Id, out var win)) Apply(win);
            return;
        }
        foreach (var win in Instances.Values)
            if (win._stack.BlurRadius == null || win._stack.BorderWidth == null) Apply(win);

        static void Apply(StackWindow win)
        {
            win.ApplyAppearance();
            win._panel?.ApplyAppearance();
        }
    }

    private void ApplyAppearance()
    {
        FramePath.StrokeThickness = _stack.BorderWidth ?? ConfigStore.Settings.BorderWidth;
        if (_strokeColor != _stack.BorderColor)
        {
            _strokeColor = _stack.BorderColor;
            try
            {
                FramePath.Stroke = new SolidColorBrush((System.Windows.Media.Color)
                    System.Windows.Media.ColorConverter.ConvertFromString(_strokeColor ?? "#99FFFFFF"));
            }
            catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException)
            {
                FramePath.Stroke = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x99, 255, 255, 255));
            }
        }

        double radius = _stack.BlurRadius ?? ConfigStore.Settings.BlurRadius;
        if (_blurRadius == radius) return;
        bool wasOff = _blurRadius <= 0;
        _blurRadius = radius;
        if (radius <= 0)
        {
            _liveBackdrop?.Hide();
            _backdropVersion++;
            _wallpaperBounds = Rect.Empty;
            BackdropImage.Background = null;
            BackdropImage.Visibility = Visibility.Collapsed;
            // 分层窗口需要至少 1/255 的透明度才能接收点击。
            Tint.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(1, 0, 0, 0));
            return;
        }
        if (wasOff) Tint.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x40, 0, 0, 0));
        if (wasOff) SyncBackdrop();
        else if (BackdropImage.Effect is BlurEffect blur) blur.Radius = radius;
        else if (_liveBackdrop != null && Scene.IsVisible) UpdateMaskIntensity();
    }

    private void OnPanelOpacityChanged(object? sender, EventArgs args)
    {
        if (_liveBackdrop != null && _blurRadius > 0 && Scene.IsVisible) UpdateMaskIntensity();
    }

    private void UpdateMaskIntensity()
    {
        if (!_liveBackdrop!.SetBlur(_blurRadius * VisualTreeHelper.GetDpi(this).DpiScaleX, RootGrid.Opacity))
            UseWallpaper();
    }

    private void SyncBackdrop()
    {
        if (_closed || _blurRadius <= 0 || !Scene.IsVisible) return;
        if (!_useWallpaper && _liveBackdrop == null)
        {
            _liveBackdrop = LiveBackdrop.Create();
            if (_liveBackdrop != null) QueueOrderCheck();
            else _useWallpaper = true;
        }
        if (_liveBackdrop != null)
        {
            if (_liveBackdrop.Place(GetHandle(), BoundsPx(), VisualTreeHelper.GetDpi(this).DpiScaleX))
                UpdateMaskIntensity();
            else UseWallpaper();
            return;
        }
        UseWallpaper();
    }

    private void UseWallpaper()
    {
        _useWallpaper = true;
        _liveBackdrop?.Dispose();
        _liveBackdrop = null;
        BackdropImage.Visibility = Visibility.Visible;
        if (BackdropImage.Effect is not BlurEffect blur)
            BackdropImage.Effect = blur = new BlurEffect { RenderingBias = RenderingBias.Performance };
        blur.Radius = _blurRadius;
        RefreshWallpaper();
    }

    private void OnConfigChanged()
    {
        if (ConfigStore.FindStack(_stack.Id) == null)
        {
            Close();
            return;
        }
        FinishMotion();
        ApplyAppearance();
        RefreshView();
        if (_panel != null)
        {
            _panel.ApplyAppearance();
            _panel.RefreshView();
            if (IsExpanded) PositionPanel();
        }
    }

    // ---------- 视图刷新 ----------

    private void RefreshView()
    {
        NameText.Text = _stack.Name;
        ExpandedName.Text = _stack.Name;
        int n = _stack.Members.Count;
        bool empty = n == 0;
        CountText.Text = empty ? "拖入图标" : $"{n} 项";

        EmptySign.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        FanPlate.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;

        if (IsPanel)
        {
            EmptyHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            BuildMemberPanel();
            return;
        }
        IconCache.Set(FanFront, n > 0 ? _stack.Members[0].OpenPath : null);
        IconCache.Set(FanMid, n > 1 ? _stack.Members[1].OpenPath : null);
        IconCache.Set(FanBack, n > 2 ? _stack.Members[2].OpenPath : null);
        FanMid.Visibility = n >= 2 ? Visibility.Visible : Visibility.Collapsed;
        FanBack.Visibility = n >= 3 ? Visibility.Visible : Visibility.Collapsed;
        // 先让各堆的封面图标加载，空闲时准备首屏成员，首次点击也能完整展开。
        if (n > 3)
            Dispatcher.InvokeAsync(() =>
            {
                if (_closed) return;
                foreach (var member in _stack.Members.Skip(3).Take(29))
                    _ = IconCache.GetAsync(member.OpenPath);
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void BuildMemberPanel()
    {
        MemberPanel.Children.Clear();
        _selectedItem = null;
        _lastClickedMember = null;
        foreach (var member in _stack.Members)
        {
            var item = new Grid
            {
                Width = 96,
                Height = 96,
                Margin = new Thickness(4),
                Tag = member,
                Cursor = Cursors.Hand,
                // 必须有背景才能整格命中：否则图标/名字以外的格子空处会穿透到外层，
                // 被当成「点击框体空白」把堆收起（双击点偏一点就打不开）
                Background = Brushes.Transparent,
            };
            item.ToolTip = member.OpenPath;

            var icon = new Image
            {
                Width = 48,
                Height = 48,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 0, 0),
            };
            IconCache.Set(icon, member.OpenPath);
            var name = new TextBlock
            {
                Text = VirtualShellItems.MemberDisplayName(member.Path),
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

            item.MouseLeftButtonDown += (_, e) =>
            {
                // 桌面同款：双击的第二下按下就打开（有的输入路径只在 Down 上报 ClickCount=2）
                if (e.ClickCount == 2)
                {
                    e.Handled = true;
                    TryOpenMember(member);
                }
            };
            item.MouseLeftButtonUp += (_, e) =>
            {
                var cp = System.Windows.Forms.Cursor.Position;
                var pos = new Point(cp.X, cp.Y);
                if (e.ClickCount == 2 || IsManualDoubleClick(member, pos))
                {
                    e.Handled = true;
                    ClearSelection();
                    TryOpenMember(member);
                    return;
                }
                SelectItem(item);
            };
            item.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                SelectItem(item);
                ShowMemberMenu(item, member);
            };
            MemberPanel.Children.Add(item);
        }
    }

    // ---------- 单击选中 / 双击打开 ----------

    private Grid? _selectedItem;
    private StackMember? _lastClickedMember;
    private Point _lastClickPos;   // 屏幕物理像素
    private long _lastClickMs;
    private long _lastOpenMs;

    private static readonly SolidColorBrush SelectedBrush =
        new(System.Windows.Media.Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));

    /// <summary>系统双击时间/容差内的同一成员再次单击 = 双击（WPF ClickCount 不可靠时的兜底）。</summary>
    private bool IsManualDoubleClick(StackMember member, Point pos)
    {
        long now = Environment.TickCount64;
        var (timeMs, tolX, tolY) = NativeMethods.DoubleClickSettings();
        // 容差放宽到 4 倍：比系统矩形更宽容，点偏几像素也能算同一次双击
        bool hit = _lastClickedMember == member
            && now - _lastClickMs <= timeMs
            && Math.Abs(pos.X - _lastClickPos.X) <= tolX * 4
            && Math.Abs(pos.Y - _lastClickPos.Y) <= tolY * 4;
        _lastClickedMember = member;
        _lastClickPos = pos;
        _lastClickMs = now;
        return hit;
    }

    /// <summary>同一次双击手势可能在 Down 和 Up 都命中，只允许真正启动一次。</summary>
    private void TryOpenMember(StackMember member)
    {
        long now = Environment.TickCount64;
        if (now - _lastOpenMs < 500) return;
        _lastOpenMs = now;
        _lastClickedMember = null;
        OpenMember(member);
    }

    private void SelectItem(Grid item)
    {
        if (_selectedItem == item) return;
        if (_selectedItem is Grid prev) prev.Background = Brushes.Transparent;
        item.Background = SelectedBrush;
        _selectedItem = item;
    }

    private void ClearSelection()
    {
        if (_selectedItem is Grid prev) prev.Background = Brushes.Transparent;
        _selectedItem = null;
    }

    // ---------- 展开 / 收起 ----------

    private void ToggleExpand()
    {
        if (IsExpanded) { Collapse(); return; }
        // A → B → A 时保留 A 正在回收的图标，切回后从当前帧接着展开。
        if (_folding == this) _folding = null;
        else _folding?.FinishMotion();
        _panel ??= new StackWindow(_stack, this);
        _panel.ClearSelection();
        _panel._lastClickedMember = null;
        if (!_inMotion)
        {
            _panel.RootGrid.Opacity = 0;
            _panel.MemberScroll.ScrollToTop();
        }
        // 先准备新面板，避免旧堆已收完，新窗口还在等待首次布局。
        if (!_inMotion) PositionPanel();
        _active?.Collapse(switching: true);
        _active = this;
        ActiveMark.Visibility = Visibility.Visible;
        NativeMethods.ListenForOutsideClicks(_panel.GetHandle());
        AnimateStack();
    }

    private void PositionPanel(bool prepare = false)
    {
        if (_panel == null || _closed) return;
        var anchor = BoundsPx();
        var work = ScreenUtil.WorkAreaAt(anchor.X + anchor.Width / 2, anchor.Y + anchor.Height / 2);
        var area = new Rect(work.X, work.Y, work.Width, work.Height);
        var others = Instances.Values.Where(w => w != this).Select(w => w.BoundsPx()).ToArray();
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var target = LayoutSnapper.PlacePanel(anchor, area, others, _stack.Members.Count, scale);
        FoldBadge.RenderTransformOrigin = new Point(0.5, 0.5);
        FoldBadge.RenderTransform = new RotateTransform(target.Bottom <= anchor.Top ? 0 :
            target.Top >= anchor.Bottom ? 180 : target.Right <= anchor.Left ? -90 : 90);
        _panel.SetPanelBounds(target, anchor, scale, prepare);
        if (!prepare) _panel.SyncBackdrop();
    }

    private Rect BoundsPx()
    {
        var r = NativeMethods.GetWindowRectPhysical(GetHandle());
        if (!IsPanel) return new Rect(r.X, r.Y, r.W, r.H);
        var margin = RootGrid.Margin;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return new Rect(r.X + Math.Round(margin.Left * scale), r.Y + Math.Round(margin.Top * scale),
            Math.Max(0, r.W - Math.Round((margin.Left + margin.Right) * scale)),
            Math.Max(0, r.H - Math.Round((margin.Top + margin.Bottom) * scale)));
    }

    private void Collapse(bool switching = false)
    {
        if (!IsExpanded) return;
        var anchor = _active!;
        _active = null;
        NativeMethods.ListenForOutsideClicks(IntPtr.Zero);
        anchor.ActiveMark.Visibility = Visibility.Collapsed;
        if (anchor._panel is { _closed: false } panel)
        {
            panel.ClearSelection();
            panel._pressed = panel._dragged = false;
            panel.RootGrid.ReleaseMouseCapture();
            if (_folding != null && _folding != anchor) _folding.FinishMotion();
            anchor.AnimateStack(switching);
        }
    }

    private void ClampIntoWorkArea()
    {
        var rect = BoundsPx();
        var (x, y) = ScreenUtil.ClampToWorkArea(rect.X, rect.Y, rect.Width, rect.Height);
        if (IsPanel)
            SetPanelBounds(new Rect(x, y, rect.Width, rect.Height), _anchor!.BoundsPx(),
                VisualTreeHelper.GetDpi(this).DpiScaleX, false);
        else if (Math.Abs(x - rect.X) > 1 || Math.Abs(y - rect.Y) > 1)
            NativeMethods.SetWindowPosPx(GetHandle(), x, y);
    }

    // ---------- 鼠标：单击展开 / 拖动移动 ----------

    private void HookEvents()
    {
        RootGrid.DragOver += HandleDragOver;
        RootGrid.Drop += HandleDrop;
        if (IsPanel)
        {
            // 已落位的动画图层不影响选择和双击，保留到下一次收起。
            RootGrid.PreviewMouseDown += (_, _) => { if (_anchor!._inMotion) _anchor.FinishMotion(); };
            RootGrid.PreviewMouseWheel += (_, _) => { if (_anchor!._inMotion) _anchor.FinishMotion(); };
        }
        CollapseButton.Click += (_, _) => Collapse();
        RootGrid.LostMouseCapture += (_, e) =>
        {
            if (e.OriginalSource == RootGrid) _pressed = _dragged = false;
        };

        RootGrid.PreviewMouseLeftButtonDown += (_, e) =>
        {
            // 成员优先：交给成员自己的单击/双击逻辑（动画中也允许点成员）
            if (FindAncestor<Button>(e.OriginalSource as DependencyObject) != null) return;
            if (FindMember(e.OriginalSource as DependencyObject) != null) return;
            if (FindAncestor<System.Windows.Controls.Primitives.ScrollBar>(e.OriginalSource as DependencyObject) != null) return;
            _pressed = true;
            _dragged = false;
            _pressScreen = System.Windows.Forms.Cursor.Position;
            var rect = NativeMethods.GetWindowRectPhysical(GetHandle());
            _dragOriginWin = ((int)rect.X, (int)rect.Y);
            RootGrid.CaptureMouse();
        };

        RootGrid.PreviewMouseMove += (_, e) =>
        {
            if (!_pressed) return;
            if (Mouse.LeftButton != MouseButtonState.Pressed)
            {
                // 捕获丢失等异常路径：按键已松开，收尾（避免窗口跟着悬停鼠标走）
                _pressed = false;
                _dragged = false;
                RootGrid.ReleaseMouseCapture();
                return;
            }
            var now = System.Windows.Forms.Cursor.Position;
            if (!_dragged)
            {
                double dx0 = now.X - _pressScreen.X, dy0 = now.Y - _pressScreen.Y;
                if (Math.Sqrt(dx0 * dx0 + dy0 * dy0) <= DragThresholdPx) return;
                _dragged = true;
                if (IsPanel)
                    _anchor!.FinishMotion(); // 拖动面板会改变收起路径的起点
                else
                {
                    _active?.Collapse();
                    _folding?.FinishMotion();
                }
            }
            // 手动跟手拖动：不用 WPF DragMove（它走 WM_NCLBUTTONDOWN/HTCAPTION 系统循环，
            // 在 WS_EX_NOACTIVATE + 无边框窗口上不可靠）。SetWindowPosPx 不改 z 序不抢激活。
            double dx = now.X - _pressScreen.X, dy = now.Y - _pressScreen.Y;
            double px = _dragOriginWin.X + dx, py = _dragOriginWin.Y + dy;
            if (!IsPanel)
            {
                var rect = NativeMethods.GetWindowRectPhysical(GetHandle());
                double scale = Width > 0 && rect.W > 0 ? rect.W / Width : 1.0;
                double w = CollapsedW * scale, h = CollapsedH * scale;
                (px, py) = LayoutSnapper.SnapAndAvoid(px, py, w, h, OtherStackRects());
            }
            NativeMethods.SetWindowPosPx(GetHandle(), px, py);
            if (_useWallpaper && _blurRadius > 0) RefreshWallpaper();
        };

        RootGrid.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (FindMember(e.OriginalSource as DependencyObject) != null)
            {
                _pressed = false;
                return;
            }
            // 点在成员栅格的格缝/边距上（双击点偏了）：忽略，不要误收起
            if (!_dragged && InMemberGridArea(e))
            {
                _pressed = false;
                RootGrid.ReleaseMouseCapture();
                return;
            }
            bool wasDrag = _pressed && _dragged;
            bool wasClick = _pressed && !_dragged;
            _pressed = false;
            _dragged = false;
            RootGrid.ReleaseMouseCapture();
            if (wasDrag)
            {
                ClampIntoWorkArea();
                if (!IsPanel) SavePosition();
                SyncBackdrop();
            }
            else if (wasClick)
            {
                ToggleExpand();
            }
        };
    }

    private void SavePosition()
    {
        ResolveOverlapOnShow(this);
        var rect = NativeMethods.GetWindowRectPhysical(GetHandle());
        _stack.X = rect.X;
        _stack.Y = rect.Y;
        _stack.Monitor = ScreenUtil.DeviceNameAt(rect.X + rect.W / 2, rect.Y + rect.H / 2);
        ConfigStore.SaveStacks();
    }

    private List<Rect> OtherStackRects() =>
        Instances.Values.Where(w => w != this).Select(w => w.BoundsPx()).ToList();

    // 只考虑已定位的真实窗口。拔掉副屏或改变缩放时，不能用已经出界的存档坐标避让。
    private static void ResolveOverlapOnShow(StackWindow win)
    {
        var rect = win.BoundsPx();
        if (rect.Width < 1 || rect.Height < 1) return;
        var others = Instances.Values.Where(w => w != win).Select(w => w.BoundsPx()).ToArray();
        if (!others.Any(r => LayoutSnapper.StrictOverlap(rect, r))) return;
        var area = ScreenUtil.WorkAreaAt(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        var (x, y) = LayoutSnapper.PlaceExpanded(rect.X, rect.Y, rect.Width, rect.Height,
            LayoutSnapper.GapPx, new Rect(area.X, area.Y, area.Width, area.Height), others);
        NativeMethods.SetWindowPosPx(win.GetHandle(), x, y);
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

    /// <summary>点击是否落在成员栅格区域内（含格子之间的缝与边距）。</summary>
    private bool InMemberGridArea(MouseButtonEventArgs e)
    {
        if (!IsPanel || MemberPanel.ActualWidth <= 0 || MemberPanel.ActualHeight <= 0)
            return false;
        var p = e.GetPosition(MemberPanel);
        return p.X >= 0 && p.Y >= 0
            && p.X <= MemberPanel.ActualWidth && p.Y <= MemberPanel.ActualHeight;
    }

    private async void RefreshWallpaper()
    {
        if (_closed || !Scene.IsVisible || _blurRadius <= 0) return;
        var bounds = BoundsPx();
        if (bounds == _wallpaperBounds || bounds.Width < 1 || bounds.Height < 1) return;
        _wallpaperBounds = bounds;
        int version = ++_backdropVersion;
        double padding = 72 * VisualTreeHelper.GetDpi(this).DpiScaleX;
        bounds.Inflate(padding, padding);
        var brush = await BackdropCapture.GetAsync(bounds);
        if (_closed || version != _backdropVersion) return;
        BackdropImage.Background = brush;
    }

    // ---------- 菜单 ----------

    /// <summary>带命名弹窗的新建堆叠；用户取消返回 null。</summary>
    internal static StackModel? NewStackInteractive(Window? owner = null)
    {
        var name = PromptDialog.Show("新建堆叠", $"堆叠 {ConfigStore.Stacks.Count + 1}", owner);
        if (string.IsNullOrWhiteSpace(name)) return null;
        var stack = ConfigStore.CreateStack(name.Trim(), physicalCenter: true);
        ConfigStore.SaveStacks();
        ShowFor(stack);
        return stack;
    }

    private void BuildStackMenu()
    {
        StackMenu.Items.Clear();
        StackMenu.Items.Add(MakeMenuItem("新建堆叠…", (_, _) => NewStackInteractive(this)));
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
                    item.Header = IsExpanded ? "收起" : "展开";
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
        menu.Items.Add(MakeMenuItem("打开", (_, _) => OpenMember(member)));
        if (!VirtualShellItems.IsShellPath(member.Path))
        {
            menu.Items.Add(MakeMenuItem("重新指定启动文件…", (_, _) =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "选择新的启动文件（原来收纳的文件会保留）",
                    DereferenceLinks = false,
                    Filter = "程序和快捷方式|*.exe;*.lnk;*.url|所有文件|*.*"
                };
                if (dialog.ShowDialog(this) != true) return;
                member.LaunchPath = dialog.FileName;
                ConfigStore.SaveStacks();
                ConfigStore.RaiseChanged();
            }));
            if (member.LaunchPath != null)
                menu.Items.Add(MakeMenuItem("恢复原启动文件", (_, _) =>
                {
                    member.LaunchPath = null;
                    ConfigStore.SaveStacks();
                    ConfigStore.RaiseChanged();
                }));
        }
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
        if (!VirtualShellItems.IsShellPath(member.Path))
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


    /// <summary>启动成员；设置开启时启动成功后自动收起本堆。</summary>
    private async void OpenMember(StackMember member)
    {
        try
        {
            string path = member.OpenPath;
            await Task.Run(() => Process.Start(ShortcutResolver.StartInfo(path))?.Dispose());
            if (!_closed && IsExpanded && ConfigStore.Settings.AutoCollapseOnOpen) Collapse();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"无法启动 {Path.GetFileName(member.Path)}\n{ex.Message}",
                "FoldDesktop", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------- 拖放 ----------

    private static string[] DropFiles(DragEventArgs e)
    {
        try
        {
            return e.Data.GetData(DataFormats.FileDrop, false) as string[] ?? [];
        }
        catch (System.Runtime.InteropServices.COMException) { return []; }
    }

    private void HandleDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var files = DropFiles(e);
        var roots = StoreManager.DesktopRoots();
        var effect = files.Length > 0
            ? (files.All(f => StoreManager.IsOnDesktop(f, roots)) ? DragDropEffects.Move : DragDropEffects.Copy)
            : (VirtualShellItems.TryResolve(e.Data, out _) ? DragDropEffects.Copy : DragDropEffects.None);
        e.Effects = effect & e.AllowedEffects;
    }

    private void HandleDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        var files = DropFiles(e);
        if (files.Length == 0)
        {
            if (!VirtualShellItems.TryResolve(e.Data, out var shellPath) ||
                _stack.Members.Any(m => string.Equals(m.Path, shellPath, StringComparison.OrdinalIgnoreCase))) return;
            _stack.Members.Add(new StackMember { Path = shellPath });
            ConfigStore.SaveStacks();
            ConfigStore.RaiseChanged();
            e.Effects = DragDropEffects.Copy;
            return;
        }

        var roots = StoreManager.DesktopRoots();
        var errors = new List<string>();
        int moved = 0, referenced = 0;
        foreach (var file in files.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                bool desktop = StoreManager.IsOnDesktop(file, roots);
                if (desktop && !e.AllowedEffects.HasFlag(DragDropEffects.Move))
                    throw new IOException("来源不允许移动，未收纳。");
                if (!StoreManager.Add(ConfigStore.Root, _stack, file, roots, ConfigStore.SaveStacks)) continue;
                if (desktop) moved++;
                else referenced++;
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(file)}：{ex.Message}");
            }
        }
        if (moved == files.Length)
        {
            // Shell 优化移动：目标已移走源文件。不能返回 MOVE 让源再次删除。
            try
            {
                e.Data.SetData("Performed DropEffect", new MemoryStream(BitConverter.GetBytes(0)));
                e.Data.SetData("Logical Performed DropEffect",
                    new MemoryStream(BitConverter.GetBytes((int)DragDropEffects.Move)));
            }
            catch { /* 部分拖放源仅允许读取。返回 NONE 仍能防止源端重复删除。 */ }
        }
        else if (referenced > 0)
            e.Effects = DragDropEffects.Copy & e.AllowedEffects;

        if (moved + referenced > 0)
        {
            IconCache.Clear();
            ConfigStore.RaiseChanged();
        }
        if (errors.Count > 0)
            MessageBox.Show(string.Join("\n", errors), "部分文件未能收纳",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
