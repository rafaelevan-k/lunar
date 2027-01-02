using System.ComponentModel;
using Lunar.Application.Abstractions.System;
using Lunar.Desktop.Resources;

namespace Lunar.Desktop.Features.Tray;

/// <summary>What the usage panel shows (FE-73, ADR-0050): memory, processor and graphics card. Read only between <see cref="Resume"/> and <see cref="Pause"/>. UI thread only.</summary>
internal sealed class UsageViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly IPcLoadSource _source;
    private readonly Action<Action> _post;
    private readonly TrayLoad _ram = new(Strings.Get("Tray.Ram"), () => Strings.Get("Tray.Memory"));
    private readonly TrayLoad _cpu = new(Strings.Get("Tray.Cpu"), () => Strings.Get("Tray.Processor"));
    private readonly TrayLoad _gpu = new(Strings.Get("Tray.Gpu"), () => Strings.Get("Tray.Graphics"));
    private bool _running;

    public UsageViewModel(IPcLoadSource source, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(post);
        _source = source;
        _post = post;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<TrayLoad> Loads => [_ram, _cpu, _gpu];

    /// <summary>The rings do not move.</summary>
    public bool IsStill { get; private set; }

    internal void SetStill(bool still)
    {
        if (IsStill == still)
            return;
        IsStill = still;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsStill)));
    }

    public void Resume()
    {
        if (_running)
            return;
        _running = true;
        _source.Changed += OnLoad;
        _source.Start();
    }

    public void Pause()
    {
        if (!_running)
            return;
        _running = false;
        _source.Changed -= OnLoad;
        _source.Stop();
    }

    public void Dispose() => Pause();

    private void OnLoad(PcLoad load) => _post(() =>
    {
        if (!_running)
            return;
        _ram.Show(load.Memory);
        _cpu.Show(load.Processor);
        _gpu.Show(load.Graphics);
    });
}
