using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Lunar.Desktop.Spike.Motion;

internal enum MotionMethod
{
    /// <summary>What Lunar does today: an even curve on the pill's real size, the page after it.</summary>
    Today,

    /// <summary>Today's drawing (the real size changes in every frame) with the spring.</summary>
    A,

    /// <summary>Everything has its final size; only the outline that cuts it moves.</summary>
    B,

    /// <summary>As B, with the page drawn once as a picture that is scaled while it moves.</summary>
    C
}

/// <summary>
/// A stand-in island for FE-48. The window has a fixed size with room for the spring to go past its target. Sizes are those of the product.
/// <paramref name="zoom"/> makes the picture as large in pixels as another display scaling would.
/// </summary>
internal sealed class MotionIsland : Window
{
    private const double Room = 16;
    private const double WidthPeriod = 0.34;  // the width is slightly ahead of the height
    private const double HeightPeriod = 0.38;
    private const double ContentFrom = 0.4;   // the page starts to appear at 40 % of the growth

    private readonly MotionMethod _method;
    private readonly bool _notch;
    private readonly bool _reduced;
    private readonly Size _idle;
    private readonly Size _open;
    private readonly Border _pill = new() { Background = Brushes.Black, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Path _line = new() { Stroke = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255)), StrokeThickness = 1, IsHitTestVisible = false };
    private readonly Grid _content = new();
    private readonly FrameworkElement _eyes = Eyes();
    private readonly FrameworkElement _page;
    private readonly ScaleTransform _pageScale = new(1, 1);
    private readonly Spring _width;
    private readonly Spring _height;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan _last;
    private double _start;
    private bool _moving;
    private Size _from;

    public MotionIsland(MotionMethod method, bool notch, bool reduced, double zoom)
    {
        _method = method;
        _notch = notch;
        _reduced = reduced;
        _idle = notch ? new Size(230, 32) : new Size(160, 36);
        _open = notch ? new Size(680, 310) : new Size(380, 320);
        _width = new Spring(_idle.Width);
        _height = new Spring(_idle.Height);

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = (_open.Width + (2 * Room)) * zoom;
        Height = (_open.Height + Room) * zoom;

        _page = Pages(notch);
        _content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_idle.Height) });
        _content.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(_page, 1);
        _content.Children.Add(_eyes);
        _content.Children.Add(_page);
        _pill.Child = _content;

        if (IsOutlineOnly)
        {
            // The black reaches into the room, so there is something to show when the outline goes past its target.
            _pill.Width = _open.Width + (2 * Room);
            _pill.Height = _open.Height + Room;
            _content.Width = _open.Width;
            _content.Height = _open.Height;
            _content.VerticalAlignment = VerticalAlignment.Top;
            if (method == MotionMethod.C)
            {
                _page.RenderTransformOrigin = new Point(0.5, 0);
                _page.RenderTransform = _pageScale;
            }
        }

        var root = new Grid { LayoutTransform = new ScaleTransform(zoom, zoom) };
        root.Children.Add(_pill);
        root.Children.Add(_line);
        Content = root;
        Draw(new Size(_idle.Width, _idle.Height));
        SetPage(0);
        Closed += (_, _) => Stop();
    }

    public bool IsOpen { get; private set; }

    public bool IsMoving => _moving;

    /// <summary>The time between the frames of the last movement, in milliseconds.</summary>
    public List<double> Frames { get; } = [];

    /// <summary>From the request to the first frame of the last movement, in milliseconds.</summary>
    public double FirstFrame { get; private set; }

    /// <summary>1 for real time; larger is slower, to look at the details.</summary>
    public double Slowness { get; set; } = 1;

    public event Action? Finished;

    private bool IsOutlineOnly => _method is MotionMethod.B or MotionMethod.C;

    public void Toggle()
    {
        IsOpen = !IsOpen;
        var target = IsOpen ? _open : _idle;
        _from = new Size(_width.Value, _height.Value);
        _width.Target = target.Width;
        _height.Target = target.Height;
        Frames.Clear();
        FirstFrame = 0;
        _start = _clock.Elapsed.TotalMilliseconds;
        _last = TimeSpan.MinValue;
        if (_reduced)
        {
            // No movement: the new shape at once, and a short fade of the page.
            _width.Rest();
            _height.Rest();
            Draw(target);
            _page.Visibility = Visibility.Visible;
            _page.BeginAnimation(OpacityProperty, new DoubleAnimation(IsOpen ? 0 : 1, IsOpen ? 1 : 0, TimeSpan.FromMilliseconds(IsOpen ? 120 : 1)));
            Finished?.Invoke();
            return;
        }

        if (_method == MotionMethod.C)
            _page.CacheMode = new BitmapCache { RenderAtScale = Zoom * VisualTreeHelper.GetDpi(this).DpiScaleX, SnapsToDevicePixels = true };
        if (!_moving)
        {
            _moving = true;
            CompositionTarget.Rendering += OnFrame;
        }
    }

    private double Zoom => ((ScaleTransform)((FrameworkElement)Content).LayoutTransform).ScaleX;

    private double _lastFrameAt;

    private void OnFrame(object? sender, EventArgs e)
    {
        // WPF can raise this more than once for one frame.
        var frame = ((RenderingEventArgs)e).RenderingTime;
        if (frame == _last)
            return;
        var now = _clock.Elapsed.TotalMilliseconds;
        double step;
        if (_last == TimeSpan.MinValue)
        {
            FirstFrame = now - _start;
            step = 1.0 / 60;
        }
        else
        {
            Frames.Add(now - _lastFrameAt);
            step = (frame - _last).TotalSeconds;
        }

        _last = frame;
        _lastFrameAt = now;
        if (_method == MotionMethod.Today ? MoveAsToday(now - _start) : MoveOnSpring(step / Slowness))
            return;

        Stop();
        if (_method == MotionMethod.C)
            _page.CacheMode = null; // sharp text and live controls once it rests
        Finished?.Invoke();
    }

    private void Stop()
    {
        if (_moving)
            CompositionTarget.Rendering -= OnFrame;
        _moving = false;
    }

    // 260 ms and 200 ms with an even curve; the page fades in for 150 ms afterwards, and out in the first 80 ms.
    private bool MoveAsToday(double elapsed)
    {
        elapsed /= Slowness;
        var duration = IsOpen ? 260.0 : 200.0;
        var t = Math.Min(1, elapsed / duration);
        var eased = t < 0.5 ? 4 * t * t * t : 1 - (Math.Pow((-2 * t) + 2, 3) / 2);
        _width.Rest();
        _height.Rest();
        var size = new Size(_from.Width + ((_width.Target - _from.Width) * eased), _from.Height + ((_height.Target - _from.Height) * eased));
        Draw(size);
        SetPage(IsOpen ? Math.Clamp((elapsed - duration) / 150, 0, 1) : Math.Clamp(1 - (elapsed / 80), 0, 1));
        return elapsed < (IsOpen ? duration + 150 : duration);
    }

    private bool MoveOnSpring(double seconds)
    {
        var pace = IsOpen ? 1 : 0.85; // closing is a little quicker
        _width.Step(seconds, WidthPeriod * pace);
        _height.Step(seconds, HeightPeriod * pace);
        var settled = _width.IsSettled && _height.IsSettled;
        if (settled)
        {
            _width.Rest();
            _height.Rest();
        }

        Draw(new Size(_width.Value, _height.Value));
        var grown = (_height.Value - _idle.Height) / (_open.Height - _idle.Height);
        SetPage(Math.Clamp((grown - ContentFrom) / (1 - ContentFrom), 0, 1));
        _pageScale.ScaleX = _pageScale.ScaleY = _width.Value / _open.Width; // as wide as the outline, so nothing is cut off at the sides
        return !settled;
    }

    /// <summary>Opens or closes in fixed steps without a clock and draws a picture at each time, to look at the shapes.</summary>
    internal List<RenderTargetBitmap> Strip(IReadOnlyList<int> times)
    {
        IsOpen = !IsOpen;
        _from = new Size(_width.Value, _height.Value);
        _width.Target = IsOpen ? _open.Width : _idle.Width;
        _height.Target = IsOpen ? _open.Height : _idle.Height;
        var pictures = new List<RenderTargetBitmap>();
        var root = (FrameworkElement)Content;
        for (var ms = 0; ms <= times[^1]; ms += 5)
        {
            _ = _method == MotionMethod.Today ? MoveAsToday(ms) : ms > 0 && MoveOnSpring(0.005);
            if (!times.Contains(ms))
                continue;
            UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            pictures.Add(bitmap);
        }

        return pictures;
    }

    private void SetPage(double opacity)
    {
        _page.Visibility = opacity > 0 ? Visibility.Visible : Visibility.Hidden;
        _page.Opacity = opacity;
    }

    private void Draw(Size size)
    {
        var width = Math.Max(4, size.Width);
        var height = Math.Max(4, size.Height);
        if (!IsOutlineOnly)
        {
            _pill.Width = width;
            _pill.Height = height;
        }

        // The outline in the coordinates of the pill element: centred, the top edge fixed.
        var left = IsOutlineOnly ? (_pill.Width - width) / 2 : 0;
        _pill.Clip = Outline(left, width, height);
        if (_notch)
            return; // it blends into the screen's edge and has no line

        var line = Outline(((_open.Width + (2 * Room) - width) / 2) + 0.5, width - 1, height - 1, 0.5);
        _line.Data = line;
    }

    private Geometry Outline(double left, double width, double height, double top = 0)
    {
        Geometry shape;
        if (!_notch)
        {
            var r = Math.Min(height / 2, 24);
            shape = new RectangleGeometry(new Rect(left, top, width, height), r, r);
        }
        else
        {
            const double s = 8;
            var r = Math.Min(height * 0.3, 28);
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(left, 0), true, true);
                c.LineTo(new Point(left + width, 0), true, false);
                c.ArcTo(new Point(left + width - s, s), new Size(s, s), 0, false, SweepDirection.Counterclockwise, true, false);
                c.LineTo(new Point(left + width - s, height - r), true, false);
                c.ArcTo(new Point(left + width - s - r, height), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                c.LineTo(new Point(left + s + r, height), true, false);
                c.ArcTo(new Point(left + s, height - r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                c.LineTo(new Point(left + s, s), true, false);
                c.ArcTo(new Point(left, 0), new Size(s, s), 0, false, SweepDirection.Counterclockwise, true, false);
            }

            shape = g;
        }

        shape.Freeze();
        return shape;
    }

    // ---- stand-in content: about as much to lay out and draw as the real six pages -----------------------------------

    private static StackPanel Eyes()
    {
        var eyes = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < 2; i++)
            eyes.Children.Add(new Ellipse { Width = 12, Height = 16, Fill = Brushes.White, Margin = new Thickness(5, 0, 5, 0) });
        return eyes;
    }

    // Like the product's swiper: six pages side by side, each as large as the viewport, laid out again when its size changes.
    private static Grid Pages(bool notch)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        for (var i = 0; i < 6; i++)
            strip.Children.Add(Page(i, notch));
        var canvas = new Canvas { ClipToBounds = true };
        canvas.Children.Add(strip);
        canvas.SizeChanged += (_, e) =>
        {
            strip.Height = e.NewSize.Height;
            foreach (FrameworkElement page in strip.Children)
            {
                page.Width = e.NewSize.Width;
                page.Height = e.NewSize.Height;
            }
        };
        var viewport = new Grid { Margin = new Thickness(notch ? 16 : 8, 0, notch ? 16 : 8, 12) };
        viewport.Children.Add(canvas);
        return viewport;
    }

    private static Grid Page(int number, bool notch)
    {
        var soft = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255));
        var accent = new SolidColorBrush(Color.FromRgb((byte)(90 + (number * 25)), 150, 255));
        var picture = new LinearGradientBrush(Color.FromRgb(230, 110, 90), Color.FromRgb(70, 60, 160), 45);
        var stack = new StackPanel { Margin = new Thickness(8, 4, 8, 0) };
        var media = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        media.Children.Add(new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(12), Background = picture });
        media.Children.Add(new TextBlock
        {
            Text = "Judul lagu yang cukup panjang untuk dipotong\nNama penyanyi, nama album",
            Foreground = Brushes.White,
            FontSize = 14,
            Margin = new Thickness(12, 8, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        stack.Children.Add(media);
        for (var row = 0; row < 3; row++)
        {
            var card = new DockPanel { Height = 44, LastChildFill = true };
            var toggle = new Border { Width = 40, Height = 22, CornerRadius = new CornerRadius(11), Background = accent, Margin = new Thickness(8, 0, 10, 0) };
            toggle.Child = new Ellipse { Width = 16, Height = 16, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 3, 0) };
            DockPanel.SetDock(toggle, Dock.Right);
            card.Children.Add(toggle);
            card.Children.Add(new TextBlock { Text = "Baris " + (row + 1), Foreground = Brushes.White, FontSize = 13, Width = notch ? 120 : 60, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) });
            card.Children.Add(new Slider { Value = 0.3 + (row * 0.2), Maximum = 1, VerticalAlignment = VerticalAlignment.Center });
            stack.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = soft, Margin = new Thickness(0, 0, 0, 6), Child = card });
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        for (var i = 0; i < 5; i++)
            buttons.Children.Add(new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = soft, Margin = new Thickness(5, 0, 5, 0) });
        stack.Children.Add(buttons);
        var page = new Grid { ClipToBounds = true };
        page.Children.Add(stack);
        return page;
    }
}
