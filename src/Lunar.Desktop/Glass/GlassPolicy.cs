using System.ComponentModel;
using System.Windows;
using Lunar.Application.Abstractions.System;

namespace Lunar.Desktop.Glass;

/// <summary>
/// Whether Lunar may draw glass at all (ADR-0049 §7). Solid with High Contrast and with the transparency effects of Windows off. UI thread only.
/// </summary>
internal sealed class GlassPolicy : IDisposable
{
    private readonly ISystemThemeSource _system;
    private readonly Action<Action> _post;
    private readonly Func<bool> _highContrast;
    private bool _disposed;

    public GlassPolicy(ISystemThemeSource system, Action<Action> post, Func<bool>? highContrast = null)
    {
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(post);
        _system = system;
        _post = post;
        _highContrast = highContrast ?? (() => SystemParameters.HighContrast);
        IsSolid = Decide();
        _system.Changed += OnChanged;
        SystemParameters.StaticPropertyChanged += OnParameter;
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
    }

    private bool Decide() => _highContrast() || !_system.TransparencyEffects;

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
