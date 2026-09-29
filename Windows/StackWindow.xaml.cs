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
    private const double CollapsedW = 84;
    private const double CollapsedH = 96;
    private const double DragThresholdPx = 4;

    private static readonly Dictionary<string, StackWindow> Instances = new();

    private readonly StackModel _stack;
    private bool _expanded;
    private bool _pressed;
    private bool _dragged;
    private System.Drawing.Point _pressScreen;
    private (int X, int Y) _dragOriginWin;
    private bool _animating;
    private Geometry? _frameGeometry;
    private (double X, double Y)? _originPos;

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
        SizeChanged += (_, _) => RebuildFrameGeometry();
        Closed += (_, _) =>
        {
            ConfigStore.ConfigChanged -= OnConfigChanged;
            Instances.Remove(_stack.Id);
        };
        ConfigStore.ConfigChanged += OnConfigChanged;
    }

    private const int WM_NCHITTEST = 0x0084;

    /// <summary>窗格随尺寸变化重建超椭圆裁剪与描边。</summary>
    private void RebuildFrameGeometry()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        var geom = Superellipse.Create(w, h, Superellipse.RadiusFor(w, h));
        ClipHost.Clip = geom;
        FramePath.Data = geom;
        _frameGeometry = geom;
    }

    /// <summary>超椭圆轮廓之外的透明像素穿透点击（WPF 默认整窗 HTCLIENT 会挡住下层）。</summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_NCHITTEST) return IntPtr.Zero;
        long packed = lParam.ToInt64();
        int sx = (short)(packed & 0xFFFF);
        int sy = (short)((packed >> 16) & 0xFFFF);
        var client = NativeMethods.ScreenToClientPx(hwnd, sx, sy);
        var rect = NativeMethods.GetWindowRectPhysical(hwnd);
        if (rect.W <= 0 || rect.H <= 0 || Width <= 0) return IntPtr.Zero;

        // 物理像素客户区坐标 → WPF DIP（几何按 DIP 构建）
        double scale = rect.W / Width;
        var dip = new Point(client.X / scale, client.Y / scale);
        bool inside = _frameGeometry == null
            ? dip.X >= 0 && dip.Y >= 0 && dip.X <= Width && dip.Y <= Height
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
        ResolveOverlapOnShow(stack, win); // 堆间不重叠：历史/新建位置重叠时步进让开
        win.CaptureBackdrop(); // 定位完成后才截背景，否则截的是级联默认位置
        DesktopLayer.Attach(win.GetHandle());
        // WPF 可能在 Show 后的异步布局里再次挪动窗口（CW_USEDEFAULT 类竞态），
        // Background 再钉一次原位；有位移则重截背景。
        win.Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Background,
            new Action(() =>
            {
                var r = NativeMethods.GetWindowRectPhysical(win.GetHandle());
                if (Math.Abs(r.X - stack.X) > 1 || Math.Abs(r.Y - stack.Y) > 1)
                {
                    NativeMethods.SetWindowPosPx(win.GetHandle(), stack.X, stack.Y);
                    win.ClampIntoWorkArea();
                    win.CaptureBackdrop();
                }
            }));

        ScheduleBackdropRefills(win);
    }

    /// <summary>
    /// 冷启动（尤其开机自启）时 DWM/壁纸可能尚未就绪，首拍会截到黑屏或失败且不再重试。
    /// 1.5s / 4s / 8s 各补拍一次（幂等），等桌面就绪后自动纠正。
    /// </summary>
    private static void ScheduleBackdropRefills(StackWindow win)
    {
        foreach (var seconds in new[] { 1.5, 4.0, 8.0 })
        {
            var timer = new System.Windows.Threading.DispatcherTimer(
                System.Windows.Threading.DispatcherPriority.Background)
            { Interval = TimeSpan.FromSeconds(seconds) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                win.CaptureBackdrop();
            };
            timer.Start();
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

    private void ApplyAppearance()
    {
        // 单堆独立外观优先，null 回落全局
        double bw = _stack.BorderWidth ?? ConfigStore.Settings.BorderWidth;
        double radius = _stack.BlurRadius ?? ConfigStore.Settings.BlurRadius;
        FramePath.StrokeThickness = bw;
        try
        {
            FramePath.Stroke = new SolidColorBrush((System.Windows.Media.Color)
                System.Windows.Media.ColorConverter.ConvertFromString(
                    _stack.BorderColor ?? "#99FFFFFF"));
        }
        catch
        {
            FramePath.Stroke = new SolidColorBrush(
                System.Windows.Media.Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));
        }
        if (radius <= 0)
        {
            // 模糊 0：近隐形底——alpha=1 肉眼不可见（满足“完全透明、无黑罩”），
            // 但系统对分层窗口 alpha=0 的像素会直接穿透给下层窗口（点击被桌面吃掉），
            // alpha=1 保证 hit-test 命中本窗、点击事件进 WPF。
            BackdropImage.Effect = null;
            BackdropImage.Visibility = Visibility.Collapsed;
            Tint.Background = new SolidColorBrush(
                System.Windows.Media.Color.FromArgb(0x01, 0x00, 0x00, 0x00));
        }
        else
        {
            BackdropImage.Visibility = Visibility.Visible;
            Tint.Background = new SolidColorBrush(
                System.Windows.Media.Color.FromArgb(0x40, 0x00, 0x00, 0x00));
            if (BackdropImage.Effect is BlurEffect blur)
            {
                blur.Radius = radius;
            }
            else
            {
                BackdropImage.Effect = new BlurEffect { Radius = radius };
            }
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
        bool empty = n == 0;
        CountText.Text = empty ? "拖入图标" : $"{n} 项";

        EmptySign.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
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

            item.MouseLeftButtonUp += (_, e) =>
            {
                // 单击即打开（设计初衷：点击图标=启动）。
                // 双击时第一次 Up 的 ClickCount=1 已启动，第二次 Up(=2) 忽略——不会重复启动。
                if (e.ClickCount == 1)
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
        // 展开即置顶：旁边的堆/普通窗口都不再压住展开内容与操作（收起时 Attach 回桌面层并自动降级）
        NativeMethods.SetWindowTopmost(GetHandle(), true);
        // 记录收起态原位：放在屏幕边缘的堆，展开时会被钳进工作区，
        // 收起后必须回到这里（否则位置越展越飘）
        var r = NativeMethods.GetWindowRectPhysical(GetHandle());
        _originPos = (r.X, r.Y);
        BuildMemberPanel();
        CollapsedView.Visibility = Visibility.Collapsed;
        ExpandedView.Visibility = Visibility.Visible;
        var (w, h) = ExpandedSize();
        // 贴底向上翻、贴右向左翻：展开目标位必须让整个展开态落在工作区内
        var target = ComputeExpandedPos(r, w, h);
        AnimateSize(w, h, target);
    }

    private void Collapse()
    {
        if (!_expanded) return;
        _expanded = false;
        ExpandedView.Visibility = Visibility.Collapsed;
        CollapsedView.Visibility = Visibility.Visible;
        // 收起时位置同步动画回展开前原位（不再等动画结束瞬移）
        AnimateSize(CollapsedW, CollapsedH, _originPos);
    }

    /// <summary>展开目标位：保持收起态原点，必要时向左/上让位，使展开矩形完整落在当前屏工作区内。</summary>
    private (double X, double Y) ComputeExpandedPos(
        (double X, double Y, double W, double H) origin, double toWDip, double toHDip)
    {
        if (origin.W <= 0 || Width <= 0) return (origin.X, origin.Y);
        double scale = origin.W / Width;
        double wPx = toWDip * scale, hPx = toHDip * scale;
        var area = ScreenUtil.WorkAreaAt(origin.X + origin.W / 2, origin.Y + origin.H / 2);
        double dx = Math.Max(0, origin.X + wPx - area.Right);
        double dy = Math.Max(0, origin.Y + hPx - area.Bottom);
        double x = Math.Max(area.Left, origin.X - dx);
        double y = Math.Max(area.Top, origin.Y - dy);
        return (x, y);
    }

    private void AnimateSize(double toW, double toH, (double X, double Y)? targetPos)
    {
        _animating = true;
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(200);

        var animW = new DoubleAnimation(toW, dur) { EasingFunction = ease };
        var animH = new DoubleAnimation(toH, dur) { EasingFunction = ease };

        DoubleAnimation? animX = null, animY = null;
        if (targetPos is { } target)
        {
            var rect = NativeMethods.GetWindowRectPhysical(GetHandle());
            if (rect.W > 0 && Width > 0)
            {
                double scale = rect.W / Width;
                // Left/Top 动画走 WPF DIP（同一屏内换算一致），与尺寸动画同拍
                animX = new DoubleAnimation(Left + (target.X - rect.X) / scale, dur)
                { EasingFunction = ease };
                animY = new DoubleAnimation(Top + (target.Y - rect.Y) / scale, dur)
                { EasingFunction = ease };
            }
        }

        animH.Completed += (_, _) =>
        {
            _animating = false;
            // 幂等钉正：动画目标即最终值（尺寸+位置），防止最后一帧下发丢失
            if (targetPos is { } t)
                NativeMethods.SetWindowPosPx(GetHandle(), t.X, t.Y);
            SyncHwndSize();
            ClampIntoWorkArea();
            if (!_expanded && _originPos is { } origin)
                SavePosition(); // 收起已回到原位，写盘
            // 延后一帧再截背景：同帧 hide/截屏/show 会把尚未落到 HWND 的最终尺寸盖回旧值
            Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Background,
                new Action(() =>
                {
                    SyncHwndSize();
                    if (targetPos is { } t2)
                        NativeMethods.SetWindowPosPx(GetHandle(), t2.X, t2.Y);
                    CaptureBackdrop();
                    // 收起：Attach 回桌面层级（插到图标层上方会同时清除 TOPMOST）；
                    // 展开：保持置顶，不拉回桌面层
                    if (!_expanded)
                        DesktopLayer.Attach(GetHandle());
                }));
        };

        BeginAnimation(WidthProperty, animW);
        BeginAnimation(HeightProperty, animH);
        if (animX != null) BeginAnimation(LeftProperty, animX);
        if (animY != null) BeginAnimation(TopProperty, animY);
    }

    private void ClampIntoWorkArea()
    {
        var rect = NativeMethods.GetWindowRectPhysical(GetHandle());
        var (x, y) = ScreenUtil.ClampToWorkArea(rect.X, rect.Y, rect.W, rect.H);
        if (Math.Abs(x - rect.X) > 1 || Math.Abs(y - rect.Y) > 1)
            NativeMethods.SetWindowPosPx(GetHandle(), x, y);
    }

    /// <summary>
    /// 动画收尾强制对齐：最后一帧的 HWND resize 偶发丢失（WPF 属性已到目标值、
    /// 系统窗口尺寸却停在旧值，表现为收起后框体变长）。以宽度推 DPI 后显式设尺寸。
    /// </summary>
    private void SyncHwndSize()
    {
        if (Width <= 0 || Height <= 0) return;
        var rect = NativeMethods.GetWindowRectPhysical(GetHandle());
        if (rect.W <= 0) return;
        double scale = rect.W / Width;
        NativeMethods.SetWindowSizePx(GetHandle(), Width * scale, Height * scale);
    }

    // ---------- 鼠标：单击展开 / 拖动移动 ----------

    private void HookEvents()
    {
        RootGrid.DragOver += HandleDragOver;
        RootGrid.Drop += HandleDrop;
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
            }
            // 手动跟手拖动：不用 WPF DragMove（它走 WM_NCLBUTTONDOWN/HTCAPTION 系统循环，
            // 在 WS_EX_NOACTIVATE + 无边框窗口上不可靠）。SetWindowPosPx 不改 z 序不抢激活。
            double dx = now.X - _pressScreen.X, dy = now.Y - _pressScreen.Y;
            double px = _dragOriginWin.X + dx, py = _dragOriginWin.Y + dy;
            if (!_expanded)
            {
                // 收起态拖动：堆间吸附 + 不允许重叠（展开态是临时置顶视图，除外）
                var rect = NativeMethods.GetWindowRectPhysical(GetHandle());
                double scale = Width > 0 && rect.W > 0 ? rect.W / Width : 1.0;
                double w = CollapsedW * scale, h = CollapsedH * scale;
                (px, py) = LayoutSnapper.SnapAndAvoid(px, py, w, h, OtherStackRects(w, h));
            }
            NativeMethods.SetWindowPosPx(GetHandle(), px, py);
        };

        RootGrid.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (FindMember(e.OriginalSource as DependencyObject) != null)
            {
                _pressed = false;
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
                SavePosition();
                CaptureBackdrop();
            }
            else if (wasClick)
            {
                ToggleExpand();
            }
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

    /// <summary>其他堆的收起存档矩形（物理像素；同屏近似同一 scale）。</summary>
    private List<Rect> OtherStackRects(double w, double h)
    {
        var list = new List<Rect>();
        foreach (var s in ConfigStore.Stacks)
        {
            if (s.Id == _stack.Id) continue;
            list.Add(new Rect(s.X, s.Y, w, h));
        }
        return list;
    }

    /// <summary>
    /// 显示前防重叠：历史数据/新堆与其他堆的收起矩形相交时，向右下步进找空位并写回。
    /// 展开态是临时置顶视图，不参与——这里约束的都是收起存档位。
    /// </summary>
    private static void ResolveOverlapOnShow(StackModel stack, StackWindow win)
    {
        var rect = NativeMethods.GetWindowRectPhysical(win.GetHandle());
        if (rect.W <= 0 || win.Width <= 0) return;
        double scale = rect.W / win.Width;
        double w = CollapsedW * scale, h = CollapsedH * scale;

        var others = new List<Rect>();
        foreach (var s in ConfigStore.Stacks)
            if (s.Id != stack.Id)
                others.Add(new Rect(s.X, s.Y, w, h));
        if (others.Count == 0) return;

        double x = stack.X, y = stack.Y;
        if (!others.Any(o => LayoutSnapper.StrictOverlap(new Rect(x, y, w, h), o)))
            return;

        var area = ScreenUtil.WorkAreaAt(x + w / 2, y + h / 2);
        double step = 48 * scale;
        for (int i = 0; i < 60; i++)
        {
            if (!others.Any(o => LayoutSnapper.StrictOverlap(new Rect(x, y, w, h), o)))
                break;
            x += step;
            if (x + w > area.Right) { x = area.Left + 8; y += step; }
            if (y + h > area.Bottom) { y = area.Top + 8; }
        }
        x = Math.Min(Math.Max(x, area.Left), Math.Max(area.Left, area.Right - w));
        y = Math.Min(Math.Max(y, area.Top), Math.Max(area.Top, area.Bottom - h));

        if (Math.Abs(x - stack.X) > 1 || Math.Abs(y - stack.Y) > 1)
        {
            stack.X = x;
            stack.Y = y;
            NativeMethods.SetWindowPosPx(win.GetHandle(), x, y);
            ConfigStore.SaveStacks();
        }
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
        if (ActualWidth < 10 || ActualHeight < 10) return;
        // 无模糊（深色实心底）时不依赖截屏，跳过隐藏/截屏开销
        if ((_stack.BlurRadius ?? ConfigStore.Settings.BlurRadius) <= 0) return;
        BackdropCapture.Capture(this, BackdropHost, src => BackdropImage.Source = src);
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


    private static void Launch(StackMember member)
    {
        try
        {
            if (VirtualShellItems.IsShellPath(member.Path))
            {
                var (exe, args) = VirtualShellItems.LaunchCommand(member.Path);
                Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
                return;
            }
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
            // 系统虚拟项（此电脑/回收站…）：以引用形式接收
            e.Effects = VirtualShellItems.TryResolve(e.Data, out _) ? DragDropEffects.Copy : DragDropEffects.None;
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
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            if (VirtualShellItems.TryResolve(e.Data, out var shellPath)
                && !_stack.Members.Any(m => string.Equals(m.Path, shellPath, StringComparison.OrdinalIgnoreCase)))
            {
                _stack.Members.Add(new StackMember { Kind = "ref", Path = shellPath });
                ConfigStore.SaveStacks();
                ConfigStore.RaiseChanged();
            }
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
            return;
        }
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
