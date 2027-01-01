using System.ComponentModel;
using System.Windows;
using Lunar.Application.Abstractions.System;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Glass;

/// <summary>
/// Whether Lunar may draw glass at all (ADR-0049 §7). Solid with High Contrast, with the transparency effects of Windows off, and when Windows refused to
/// leave Lunar out of screen copies, because the glass would then show itself. UI thread only.
/// </summary>
internal sealed class GlassPolicy : IDisposable
{
    private readonly ISystemThemeSource _system;
    private readonly CaptureExclusionGuard? _capture;
    private readonly Action<Action> _post;
    private readonly Func<bool> _highContrast;
    private bool _disposed;

    public GlassPolicy(ISystemThemeSource system, CaptureExclusionGuard? capture, Action<Action> post, Func<bool>? highContrast = null)
    {
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(post);
        _system = system;
        _capture = capture;
        _post = post;
        _highContrast = highContrast ?? (() => SystemParameters.HighContrast);
        IsSolid = Decide();
        _system.Changed += OnChanged;
        SystemParameters.StaticPropertyChanged += OnParameter;
        if (_capture is not null)
            _capture.Changed += OnChanged;
    }

    public bool IsSolid { get; private set; }

    public event Action? Changed;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _system.Changed -= OnChanged;
        SystemParameters.StaticPropertyChanged -= OnParameter;
        if (_capture is not null)
            _capture.Changed -= OnChanged;
    }

    private bool Decide() => _highContrast() || !_system.TransparencyEffects || _capture?.IsRefused == true;

    private void OnParameter(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
            OnChanged();
    }

    // Also raised on other threads.
    private void OnChanged() => _post(() =>
    {
        if (_disposed || Decide() is var solid && solid == IsSolid)
            return;
        IsSolid = solid;
        Changed?.Invoke();
    });
}
