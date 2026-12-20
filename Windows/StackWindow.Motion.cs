using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Animation;
using FoldDesktop.Core;

namespace FoldDesktop.Windows;

public partial class StackWindow
{
    // 图标与内容共用一个分层窗口。透明边距只供动画经过，不参与面板布局和鼠标命中。
    private void SetPanelBounds(Rect target, Rect anchor, double scale, bool prepare)
    {
        var surface = Rect.Union(target, anchor);
        Width = surface.Width / scale;
        Height = surface.Height / scale;
        RootGrid.Margin = new Thickness((target.Left - surface.Left) / scale,
            (target.Top - surface.Top) / scale, (surface.Right - target.Right) / scale,
            (surface.Bottom - target.Bottom) / scale);
        Scene.Visibility = prepare ? Visibility.Hidden : Visibility.Visible;
        bool showing = !IsVisible;
        if (showing) Show();
        NativeMethods.SetBoundsIfChanged(GetHandle(), surface);
        if (showing) DesktopLayer.Attach(GetHandle());
        if (!_compositionChecked)
        {
            _compositionChecked = true;
            _compositor = MotionCompositor.Create(GetHandle());
        }
    }

    // 在空闲时完成首次布局。下一次桌面检查会重试被用户操作打断的准备。
    private bool _preparePending;
    private void PrepareExpansion()
    {
        _preparePending = false;
        if (_closed || _panel != null || _stack.Members.Count is 0 or > 32) return;
        if (_active?._inMotion == true || _folding != null || _pressed)
        {
            _preparePending = true;
            return;
        }
        _panel = new StackWindow(_stack, this);
        PositionPanel(prepare: true);
        _panel.UpdateLayout();
        for (int i = 0; i < _panel.MemberPanel.Children.Count; i++)
        {
            var member = MotionMember.Capture(_panel.MemberPanel, i);
            _panel._compositor?.PrepareMember(i, member);
        }
        ScheduleWindowHide();
    }

    private DispatcherTimer? _hideIdleWindows;
    private void ScheduleWindowHide()
    {
        if (_closed || IsExpanded || _panel?.IsVisible != true) return;
        if (_hideIdleWindows == null)
        {
            _hideIdleWindows = new(DispatcherPriority.ApplicationIdle)
            { Interval = TimeSpan.FromMilliseconds(1500) };
            _hideIdleWindows.Tick += (_, _) =>
            {
                if (_active?._inMotion == true || _folding != null) return;
                _hideIdleWindows.Stop();
                if (!_closed && !IsExpanded && _panel is { IsVisible: true }) _panel.Hide();
            };
        }
        _hideIdleWindows.Stop();
        _hideIdleWindows.Start();
    }

    // 合成器的生命周期与面板 HWND 相同。
    private MotionCompositor? _compositor;
    private bool _compositionChecked;
    private bool _usingComposition;
    private bool _holdingGrid;
    private readonly Stopwatch _motionClock = new();
    private DispatcherTimer? _motionEnd;
    private double _motionFrom, _motionTo;
    private double Progress => StackMotion.Progress(_motionFrom, _motionTo,
        _motionClock.Elapsed.TotalMilliseconds, _motionDuration);
    private int _motionDuration;
    private bool _inMotion;
    private static StackWindow? _folding;

    private readonly List<(MotionMember Member, StackMotion Path, int Index)> _flights = new();

    private void PrepareMembers(StackWindow panel)
    {
        panel.UpdateLayout();
        var canvas = panel.FlightCanvas;
        Rect InCanvas(FrameworkElement element) =>
            new(element.TranslatePoint(new Point(), canvas), element.RenderSize);
        Rect FromStack(FrameworkElement image) =>
            new(canvas.PointFromScreen(image.PointToScreen(new Point())), image.RenderSize);

        var grid = InCanvas(panel.MemberScroll);
        var front = FromStack(FanFront);
        var mid = FanMid.IsVisible ? FromStack(FanMid) : front;
        var back = FanBack.IsVisible ? FromStack(FanBack) : mid;
        bool vertical = grid.Bottom <= front.Top || grid.Top >= front.Bottom;
        for (int i = 0; i < panel.MemberPanel.Children.Count; ++i)
        {
            var cell = (Grid)panel.MemberPanel.Children[i];
            var icon = (Image)cell.Children[0];
            var destination = InCanvas(icon);
            if (destination.Top >= grid.Bottom) break;
            if (InCanvas(cell).Bottom <= grid.Top || destination.IsEmpty) continue;
            var source = i switch { 0 => front, 1 => mid, _ => back };
            var member = MotionMember.Capture(panel.MemberPanel, i);
            // 只隐藏原图文，保留单元格选中高亮和双击命中。
            member.SetGridVisible(false);
            _flights.Add((member, StackMotion.Create(source, destination, grid, vertical), i));
        }
    }

    private void AnimateStack(bool switching = false)
    {
        var panel = _panel!;
        if (_closed || panel._closed || panel.MemberPanel.Children.Count == 0)
        {
            FinishMotion();
            return;
        }

        _hideIdleWindows?.Stop();

        // 从已滚动或刷新过的 WPF 网格收起时，在同一帧替换静态内容。
        // 合成器保留的网格直接反向播放，避免两个渲染层同时显示一份图文。
        bool compose = _inMotion ? _usingComposition : IsExpanded || _holdingGrid;
        _motionFrom = _inMotion ? Progress : IsExpanded ? 0 : 1;
        _motionTo = IsExpanded ? 1 : 0;
        if (!_inMotion)
        {
            if (!_holdingGrid) PrepareMembers(panel);
            _holdingGrid = false;
            _inMotion = true;
        }
        if (_folding == this) _folding = null;
        if (!IsExpanded) _folding = this;
        _motionDuration = IsExpanded ? StackMotion.OpenMs : switching ? StackMotion.SwitchCloseMs : StackMotion.CloseMs;
        var duration = TimeSpan.FromMilliseconds(Math.Abs(_motionTo - _motionFrom) * _motionDuration);
        if (duration.TotalMilliseconds < 2 || _flights.Count == 0)
        {
            FinishMotion();
            return;
        }

        _usingComposition = compose && panel._compositor?.Play(_flights, VisualTreeHelper.GetDpi(panel).DpiScaleX,
            _motionFrom, _motionTo, duration.TotalSeconds) == true;
        CompositionTarget.Rendering -= RenderMotion;
        panel.FlightCanvas.Visibility = _usingComposition ? Visibility.Hidden : Visibility.Visible;
        if (!_usingComposition)
        {
            if (compose) panel._compositor?.Clear();
            PrepareSprites(panel.FlightCanvas);
            DrawMotion(_motionFrom);
            CompositionTarget.Rendering += RenderMotion;
        }

        FanPlate.Opacity = 0;
        Fade(FoldBadge, 0.06, 0.31);
        Fade(panel.RootGrid, 0.48, 0.94);
        _motionClock.Restart();
        if (_motionEnd == null)
        {
            _motionEnd = new(DispatcherPriority.Render);
            _motionEnd.Tick += (_, _) => FinishMotion(landed: true);
        }
        _motionEnd.Stop();
        _motionEnd.Interval = duration;
        _motionEnd.Start();

        void Fade(UIElement element, double start, double end)
        {
            var animation = new DoubleAnimationUsingKeyFrames { Duration = duration };
            for (int i = 0; i <= 12; i++)
            {
                double t = i / 12d;
                double opacity = StackMotion.Fade(_motionFrom + (_motionTo - _motionFrom) * t, start, end);
                animation.KeyFrames.Add(new LinearDoubleKeyFrame(opacity, KeyTime.FromPercent(t)));
            }
            element.BeginAnimation(OpacityProperty, animation);
        }
    }

    // 未安装本机组件或系统无法创建 D3D 设备时，仍沿相同轨迹展开。
    private void RenderMotion(object? sender, EventArgs e)
    {
        if (_inMotion && !_usingComposition) DrawMotion(Progress);
    }

    private void PrepareSprites(Canvas canvas)
    {
        if (canvas.Children.Count != 0) return; // 中途反向时沿用同一组元素
        foreach (var (member, path, _) in _flights)
        {
            var sprite = new Canvas
            {
                Width = path.Destination.Width, Height = path.Destination.Height,
                RenderTransform = new MatrixTransform()
            };
            Canvas.SetZIndex(sprite, -canvas.Children.Count);
            var label = new Image { Source = member.Label };
            Canvas.SetLeft(label, member.LabelOffset.X);
            Canvas.SetTop(label, member.LabelOffset.Y);
            sprite.Children.Add(new Image { Width = sprite.Width, Height = sprite.Height, Source = member.Icon.Source });
            sprite.Children.Add(label);
            canvas.Children.Add(sprite);
        }
    }

    private void DrawMotion(double progress)
    {
        var canvas = _panel!.FlightCanvas;
        for (int i = 0; i < _flights.Count; ++i)
        {
            var (member, path, index) = _flights[i];
            var sprite = (Canvas)canvas.Children[i];
            var icon = (Image)sprite.Children[0];
            if (icon.Source != member.Icon.Source) icon.Source = member.Icon.Source;
            var rect = path.At(progress);
            ((MatrixTransform)sprite.RenderTransform).Matrix =
                new Matrix(rect.Width / sprite.Width, 0, 0, rect.Height / sprite.Height, rect.X, rect.Y);
            icon.Opacity = path.OpacityAt(progress, index);
            sprite.Children[1].Opacity = path.RevealAt(progress);
        }
    }

    private void FinishMotion(bool landed = false)
    {
        if (_folding == this) _folding = null;
        if (_inMotion)
        {
            _inMotion = false;
            CompositionTarget.Rendering -= RenderMotion;
            _motionClock.Stop();
            _motionEnd?.Stop();
            FoldBadge.BeginAnimation(OpacityProperty, null);
            var view = _panel!;
            view.RootGrid.BeginAnimation(OpacityProperty, null);
            view.FlightCanvas.Visibility = Visibility.Hidden;
            view.FlightCanvas.Children.Clear();
            // 网格完全可见时保留合成器的落位画面。下次切换直接从这里收起，
            // 不让 WPF 的上一帧图标与正在回收的图标重叠。
            _holdingGrid = landed && IsExpanded && _usingComposition &&
                view.MemberScroll.ScrollableHeight == 0 &&
                _flights.Count == view.MemberPanel.Children.Count &&
                _flights.All(f => view._compositor!.IsCurrent(f.Index, f.Member));
        }

        if (!_holdingGrid || !landed)
        {
            _holdingGrid = false;
            foreach (var flight in _flights) flight.Member.SetGridVisible(true);
            _flights.Clear();
            if (_usingComposition) _panel?._compositor?.Clear();
            _usingComposition = false;
        }

        bool showBadge = IsExpanded && _stack.Members.Count > 0;
        FanPlate.Opacity = showBadge ? 0 : 1;
        FoldBadge.Opacity = showBadge ? 1 : 0;
        if (_panel is not { _closed: false } panel) return;
        if (!IsExpanded)
        {
            panel.Scene.Visibility = Visibility.Hidden;
            ScheduleWindowHide();
        }
        panel.RootGrid.Opacity = 1;
    }
}
