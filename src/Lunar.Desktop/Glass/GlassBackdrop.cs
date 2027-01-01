using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell.Models;

namespace Lunar.Desktop.Glass;

/// <summary>
/// What is behind one window, for the panes of glass in it (ADR-0049). The owner says which part of the window has glass and calls <see cref="Follow"/>
/// whenever the window moved; nothing is read while it is paused. UI thread only.
/// </summary>
internal sealed class GlassBackdrop : IDisposable
{
    private readonly Window _window;
    private readonly IBackdropWatch _watch;
    private readonly Lock _gate = new();
    private BackdropPicture? _latest;
    private WriteableBitmap? _bitmap;
    private (PixelRect Area, int Blur)? _asked;
    private Rect _region;
    private bool _disposed;

    public GlassBackdrop(IScreenBackdrop source, Window window)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(window);
        _window = window;
        _watch = source.Watch(OnPicture);
    }

    /// <summary>The picture, or null before the first one. Another object only when its size changed.</summary>
    public ImageSource? Picture => _bitmap;

    /// <summary>The part of the window that <see cref="Picture"/> shows, in units of the window.</summary>
    public Rect Region { get; private set; }

    /// <summary><see cref="Picture"/> or <see cref="Region"/> is another one.</summary>
    public event Action? Changed;

    /// <summary>The picture itself was renewed; for tests.</summary>
    internal int Pictures { get; private set; }

    /// <param name="region">The part of the window with glass, in units of the window.</param>
    public void Follow(Rect region, int blur)
    {
        if (_disposed || PresentationSource.FromVisual(_window) is null || region.Width <= 0 || region.Height <= 0)
            return;
        var from = _window.PointToScreen(region.TopLeft);
        var to = _window.PointToScreen(region.BottomRight);
        // An even number of pixels, because the picture has half of them.
        var left = (int)Math.Floor(from.X);
        var top = (int)Math.Floor(from.Y);
        var area = new PixelRect(left, top, ((int)Math.Ceiling(to.X) - left + 1) & ~1, ((int)Math.Ceiling(to.Y) - top + 1) & ~1);
        _region = region;
        if (_asked == (area, blur))
            return;
        _asked = (area, blur);
        _watch.Look(area, blur);
    }

    public void Pause()
    {
        _asked = null;
        _watch.Pause();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _watch.Dispose();
    }

    // On the thread of the watch. Only the newest picture waits for the UI thread.
    private void OnPicture(BackdropPicture picture)
    {
        lock (_gate)
        {
            var waiting = _latest is not null;
            _latest = picture;
            if (waiting)
                return;
        }

        _window.Dispatcher.BeginInvoke(DispatcherPriority.Render, Take);
    }

    private void Take()
    {
        BackdropPicture? picture;
        lock (_gate)
        {
            picture = _latest;
            _latest = null;
        }

        if (_disposed || picture is null || _asked is not { } asked || asked.Area != picture.Area)
            return; // of a place the window has left
        var renewed = _bitmap is null || _bitmap.PixelWidth != picture.Width || _bitmap.PixelHeight != picture.Height;
        if (renewed)
            _bitmap = new WriteableBitmap(picture.Width, picture.Height, 96, 96, PixelFormats.Bgr32, null);
        _bitmap!.WritePixels(new Int32Rect(0, 0, picture.Width, picture.Height), picture.Pixels, picture.Width * 4, 0);
        Pictures++;
        var elsewhere = Region != _region;
        Region = _region;
        if (renewed || elsewhere)
            Changed?.Invoke();
    }
}
