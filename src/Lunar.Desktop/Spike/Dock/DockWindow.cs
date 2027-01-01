using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Lunar.Desktop.Spike.DockLook;

/// <summary>
/// FE-70: a dock to look at, with made-up icons and values, in three designs. A: one pane. B: one pane, the numbers on a darker plate.
/// C: a pane for the apps and one for the numbers. "--dock A dark 60" is for a person; with a folder after it the picture of the screen and the
/// numbers are written and it ends by itself.
/// </summary>
internal sealed class DockWindow : Window
{
    private const double IconSize = 48;
    private const double Gap = 10;
    private const double Pad = 12;
    private const double Room = 44;     // above the glass, for icons that grow
    private const double Grow = 0.5;
    private const double Reach = 130;

    private readonly Canvas _stage = new();
    private readonly List<(FrameworkElement Glass, GlassEffect Effect)> _panes = [];
    private readonly List<FrameworkElement> _icons = [];
    private readonly FrameworkElement _meters;
    private readonly Border _plate = new() { CornerRadius = new CornerRadius(18) };
    private readonly char _design;
    private readonly bool _dark;
    private readonly double _clear;
    private readonly string? _folder;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<double> _frames = [];
    private TimeSpan _last;
    private double? _pointer;
    private Backdrop? _behind;
    private double _strength;
    private bool _sweep;
    private readonly string _stageName;

    public DockWindow(char design, bool dark, double transparency, string? folder, string stage = "")
    {
        _design = design;
        _dark = dark;
        _clear = transparency / 100;
        _folder = folder;
        _stageName = stage.Length == 0 ? "" : "-" + stage;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Width = 900;
        Height = Room + IconSize + (2 * Pad) + 10;
        var area = SystemParameters.WorkArea;
        Left = area.Left + ((area.Width - Width) / 2);
        Top = area.Bottom - Height;
        Content = _stage;
        for (var i = 0; i < (design == 'C' ? 2 : 1); i++)
        {
            var effect = new GlassEffect();
            var glass = new Rectangle { Fill = Brushes.White, Effect = effect, Height = IconSize + (2 * Pad) };
            _stage.Children.Add(glass);
            _panes.Add((glass, effect));
        }

        _plate.Visibility = design != 'A' ? Visibility.Visible : Visibility.Collapsed;
        _stage.Children.Add(_plate);
        string[] colours = ["#3B82F6", "#F97316", "#10B981", "#A855F7", "#EF4444", "#0EA5E9", "#F59E0B"];
        for (var i = 0; i < colours.Length; i++)
        {
            var c = (Color)ColorConverter.ConvertFromString(colours[i]);
            var icon = new Grid { Width = IconSize, Height = IconSize, RenderTransform = new ScaleTransform(1, 1), RenderTransformOrigin = new Point(0.5, 1) };
            icon.Children.Add(new Border { CornerRadius = new CornerRadius(12), Background = new LinearGradientBrush(Color.Multiply(c, 1.15f), Color.Multiply(c, 0.8f), 90) });
            icon.Children.Add(new TextBlock { Text = ((char)('A' + i)).ToString(), Foreground = Brushes.White, FontSize = 22, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            if (i is 1 or 4)
                icon.Children.Add(new Ellipse { Width = 4, Height = 4, Fill = Ink, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, -8) });
            _icons.Add(icon);
            _stage.Children.Add(icon);
        }

        _meters = Meters();
        _stage.Children.Add(_meters);
        MouseMove += (_, e) => _pointer = e.GetPosition(_stage).X;
        MouseLeave += (_, _) => _pointer = null;
        MouseRightButtonUp += (_, _) => Close();
        CompositionTarget.Rendering += OnFrame;
        Loaded += (_, _) => Begin();
        Closed += (_, _) =>
        {
            CompositionTarget.Rendering -= OnFrame;
            _behind?.Dispose();
        };
    }

    private Brush Ink => _dark ? Brushes.White : new SolidColorBrush(Color.FromRgb(20, 22, 28));

    private FrameworkElement Meters()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Height = IconSize };
        foreach (var (name, value, colour) in new[] { ("RAM", 75, "#34D399"), ("CPU", 19, "#60A5FA"), ("GPU", 47, "#F472B6") })
        {
            var ring = new Grid { Width = 46, Margin = new Thickness(5, 0, 5, 0) };
            var track = new Ellipse { Width = 34, Height = 34, StrokeThickness = 4, Stroke = new SolidColorBrush(_dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(60, 0, 0, 0)), VerticalAlignment = VerticalAlignment.Top };
            var angle = value / 100d * 2 * Math.PI;
            var figure = new PathFigure(new Point(17, 2), [new ArcSegment(new Point(17 + (15 * Math.Sin(angle)), 17 - (15 * Math.Cos(angle))), new Size(15, 15), 0, value > 50, SweepDirection.Clockwise, true)], false);
            ring.Children.Add(track);
            ring.Children.Add(new System.Windows.Shapes.Path { Data = new PathGeometry([figure]), Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour)), StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 34, Height = 34, VerticalAlignment = VerticalAlignment.Top });
            ring.Children.Add(new TextBlock { Text = value.ToString(CultureInfo.InvariantCulture), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 9, 0, 0) });
            ring.Children.Add(new TextBlock { Text = name, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom });
            row.Children.Add(ring);
        }

        return row;
    }

    private void Begin()
    {
        var handle = new WindowInteropHelper(this).Handle;
        _ = SetWindowDisplayAffinity(handle, 0x11);
        var dpi = VisualTreeHelper.GetDpi(this);
        var area = new Int32Rect((int)(Left * dpi.DpiScaleX), (int)((Top + Room) * dpi.DpiScaleY), (int)(Width * dpi.DpiScaleX) & ~1, (int)((IconSize + (2 * Pad)) * dpi.DpiScaleY) & ~1);
        // The clearer the glass, the less it is blurred.
        _behind = new Backdrop(Dispatcher, area, (int)Math.Round(3 + (9 * (1 - _clear))), 30);
        _behind.Start();
        var tint = _dark ? new Point4D(0.07, 0.075, 0.095, 0) : new Point4D(0.96, 0.965, 0.98, 0);
        tint.W = 0.06 + (0.86 * (1 - _clear));
        foreach (var (_, effect) in _panes)
        {
            effect.Look = new Point4D(20, _dark ? 0.35 : 0.5, 1 / dpi.DpiScaleX, 0);
            effect.Tint = tint;
        }

        // What the text needs at least, over the worst background there can be: the plate fills up what the glass does not give.
        var needed = 0.62;
        _plate.Background = new SolidColorBrush(_dark ? Color.FromArgb((byte)(255 * Math.Max(0, (needed - tint.W) / (1 - tint.W))), 14, 15, 20) : Color.FromArgb((byte)(255 * Math.Max(0, (needed - tint.W) / (1 - tint.W))), 250, 250, 252));
        if (_folder is not null)
            _ = Dispatcher.InvokeAsync(MeasureAsync, DispatcherPriority.ApplicationIdle);
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last)
            return;
        var seconds = Math.Min(0.05, (now - _last).TotalSeconds);
        if (_sweep)
        {
            _frames.Add((now - _last).TotalMilliseconds);
            _pointer = (Width / 2) + (Math.Sin(_clock.Elapsed.TotalSeconds * 1.6) * 260);
        }

        _last = now;
        _strength += ((_pointer is null ? 0 : 1) - _strength) * (1 - Math.Exp(-seconds * 16));
        Arrange(_pointer ?? double.NaN);
    }

    private double _lastPointer;

    private void Arrange(double pointer)
    {
        if (double.IsNaN(pointer))
            pointer = _lastPointer;
        _lastPointer = pointer;
        var count = _icons.Count;
        var metersWidth = 3 * 56d;
        var split = _design == 'C' ? 14d : 0;
        var plain = (count * IconSize) + ((count - 1) * Gap);
        var left = (Width - plain - metersWidth - (2 * Pad) - (_design == 'C' ? split + (2 * Pad) : 18)) / 2;
        // The size of each icon follows from its place in the plain row, so the row does not run away from the pointer.
        var scales = new double[count];
        for (var i = 0; i < count; i++)
        {
            var middle = left + Pad + (i * (IconSize + Gap)) + (IconSize / 2);
            var d = Math.Min(1, Math.Abs(pointer - middle) / Reach);
            scales[i] = 1 + (Grow * _strength * (0.5 + (0.5 * Math.Cos(Math.PI * d))));
        }

        var wide = scales.Sum(s => IconSize * (s - 1));
        var x = left + Pad - (wide / 2);
        var glassLeft = x - Pad;
        for (var i = 0; i < count; i++)
        {
            var size = IconSize * scales[i];
            var scale = (ScaleTransform)_icons[i].RenderTransform;
            scale.ScaleX = scale.ScaleY = scales[i];
            Canvas.SetLeft(_icons[i], x + ((size - IconSize) / 2));
            Canvas.SetTop(_icons[i], Room + Pad);
            x += size + Gap;
        }

        x += Pad - Gap;
        var tall = IconSize + (2 * Pad);
        if (_design == 'C')
        {
            Pane(0, glassLeft, x - glassLeft, tall);
            x += split;
            Pane(1, x, metersWidth + (2 * Pad), tall);
            Canvas.SetLeft(_meters, x + Pad);
            Canvas.SetLeft(_plate, x + 6);
            Canvas.SetTop(_plate, Room + 6);
            _plate.Width = metersWidth + (2 * Pad) - 12;
            _plate.Height = tall - 12;
        }
        else
        {
            Canvas.SetLeft(_meters, x + 6);
            Canvas.SetLeft(_plate, x);
            Canvas.SetTop(_plate, Room + 6);
            _plate.Width = metersWidth + 12;
            _plate.Height = tall - 12;
            Pane(0, glassLeft, x + metersWidth + 18 - glassLeft, tall);
        }

        Canvas.SetTop(_meters, Room + Pad + 1);
    }

    private void Pane(int index, double left, double width, double height)
    {
        var (glass, effect) = _panes[index];
        if (_behind is null || (glass.Width == width && Canvas.GetLeft(glass) == left))
            return;
        glass.Width = width;
        Canvas.SetLeft(glass, left);
        Canvas.SetTop(glass, Room);
        effect.Shape = new Point4D(width, height, 24, 18);
        if (effect.Behind is not ImageBrush brush)
            effect.Behind = brush = new ImageBrush(_behind.Picture) { ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill };
        brush.Viewbox = new Rect(left / Width, 0, width / Width, 1);
    }

    private async System.Threading.Tasks.Task MeasureAsync()
    {
        Directory.CreateDirectory(_folder!);
        var name = $"{_design}-{(_dark ? "dark" : "light")}-{_clear * 100:0}{_stageName}";
        var process = Process.GetCurrentProcess();
        await System.Threading.Tasks.Task.Delay(1500);
        process.Refresh();
        var (cpu, at, looks, changes, copy, blur) = (process.TotalProcessorTime, _clock.Elapsed, _behind!.Looks, _behind.Changes, _behind.CopyMs, _behind.BlurMs);
        await System.Threading.Tasks.Task.Delay(6000);
        process.Refresh();
        var rest = (process.TotalProcessorTime - cpu).TotalSeconds / (_clock.Elapsed - at).TotalSeconds / Environment.ProcessorCount * 100;
        var text = string.Create(CultureInfo.InvariantCulture, $"{name}; at rest {rest:0.00} % cpu; {(_behind.Looks - looks) / 6d:0} looks/s, {(_behind.Changes - changes) / 6d:0} changes/s, copy {(_behind.CopyMs - copy) / Math.Max(1, _behind.Looks - looks):0.00} ms, blur {(_behind.BlurMs - blur) / Math.Max(1, _behind.Changes - changes):0.00} ms");
        cpu = process.TotalProcessorTime;
        at = _clock.Elapsed;
        _sweep = true;
        await System.Threading.Tasks.Task.Delay(6000);
        _sweep = false;
        process.Refresh();
        var moving = (process.TotalProcessorTime - cpu).TotalSeconds / (_clock.Elapsed - at).TotalSeconds / Environment.ProcessorCount * 100;
        var frames = _frames.Skip(2).Order().ToList();
        text += string.Create(CultureInfo.InvariantCulture, $"; sweeping {moving:0.0} % cpu, {frames.Count / 6d:0} frames/s, p95 {frames[(int)(frames.Count * 0.95)]:0.0} ms, longest {frames[^1]:0.0} ms, within 20 ms {frames.Count(f => f <= 20) * 100d / frames.Count:0.0} %; memory {process.PrivateMemorySize64 / 1048576} MB");
        File.AppendAllText(System.IO.Path.Combine(_folder!, "numbers.txt"), text + Environment.NewLine);

        // The picture of the screen: the glass keeps what it has, and for a moment the window may be copied.
        _pointer = (Width / 2) - 150;
        await System.Threading.Tasks.Task.Delay(700);
        _behind.Freeze();
        await System.Threading.Tasks.Task.Delay(150);
        _ = SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0);
        await System.Threading.Tasks.Task.Delay(300);
        var dpi = VisualTreeHelper.GetDpi(this);
        using (var bitmap = new System.Drawing.Bitmap((int)(Width * dpi.DpiScaleX), (int)(Height * dpi.DpiScaleY)))
        {
            using (var g = System.Drawing.Graphics.FromImage(bitmap))
                g.CopyFromScreen((int)(Left * dpi.DpiScaleX), (int)(Top * dpi.DpiScaleY), 0, 0, bitmap.Size);
            bitmap.Save(System.IO.Path.Combine(_folder!, name + ".png"));
        }

        Close();
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);
}
