using System.ComponentModel;
using System.Windows.Input;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Settings;
using Lunar.Application.Shell.UseCases;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;
using Lunar.Domain.Shared;

namespace Lunar.Desktop.Features.Settings;

/// <summary>
/// The Settings row of the shortcut that opens the island (ADR-0032 §3–5): the switch, the field and, in words, whether the keys work or why
/// not. It lives as long as Lunar, like the shortcut it shows. Use on the UI thread.
/// </summary>
public sealed class OpenShortcutViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly SettingsService _settings;
    private readonly OpenIslandShortcut _shortcut;
    private readonly Action<Action> _post;
    private readonly IDiagnosticLog? _log;
    private readonly CancellationTokenSource _lifetime = new();
    private string _text;
    private string? _message;
    private bool _isProblem;
    private bool _disposed;

    public OpenShortcutViewModel(SettingsService settings, OpenIslandShortcut shortcut, Action<Action> post, IDiagnosticLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(shortcut);
        ArgumentNullException.ThrowIfNull(post);
        _settings = settings;
        _shortcut = shortcut;
        _post = post;
        _log = log;
        _text = settings.Current.Island.OpenShortcut;
        ToggleCommand = new AsyncRelayCommand(ToggleAsync, () => !_settings.IsReadOnly, OnFault, _lifetime.Token);
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, () => Enabled && !_settings.IsReadOnly, OnFault, _lifetime.Token);
        _settings.Changed += OnSettingsChanged;
        _shortcut.StateChanged += OnStateChanged;
        Say(_shortcut.State);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool Enabled => _settings.Current.Island.OpenShortcutEnabled;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == (value ?? string.Empty))
                return;
            _text = value ?? string.Empty;
            Raise(nameof(Text));
        }
    }

    /// <summary>Whether the shortcut works, or why not; null while it is off.</summary>
    public string? Message => _message;

    public bool IsProblem => _isProblem;

    public ICommand ToggleCommand { get; }

    public ICommand ApplyCommand { get; }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _settings.Changed -= OnSettingsChanged;
        _shortcut.StateChanged -= OnStateChanged;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private async Task ToggleAsync(CancellationToken ct)
    {
        var saved = await _settings.UpdateAsync(s => s with { Island = s.Island with { OpenShortcutEnabled = !s.Island.OpenShortcutEnabled } }, ct).ConfigureAwait(true);
        if (saved.IsFailure)
            SayNotSaved();
    }

    private async Task ApplyAsync(CancellationToken ct)
    {
        var changed = await _shortcut.ChangeAsync(Text, ct).ConfigureAwait(true);
        if (changed.IsFailure)
        {
            SayNotSaved();
            return;
        }

        if (changed.Value is not (OpenShortcutState.NotAccepted or OpenShortcutState.UsedByTranslation))
            Text = _settings.Current.Island.OpenShortcut; // written the usual way
        Say(changed.Value);
    }

    private void Say(OpenShortcutState state) => Say(
        state switch
        {
            OpenShortcutState.Working => Strings.Format("Settings.OpenShortcutWorks", _settings.Current.Island.OpenShortcut),
            OpenShortcutState.NotAccepted => Strings.Get("Settings.OpenShortcutInvalid"),
            OpenShortcutState.UsedByTranslation => Strings.Get("Settings.OpenShortcutSame"),
            OpenShortcutState.TakenByAnotherApp => Strings.Get("Translate.ShortcutTaken"),
            OpenShortcutState.Refused => Strings.Get("Translate.ShortcutRefused"),
            _ => null
        },
        state is not (OpenShortcutState.Working or OpenShortcutState.Off));

    private void Say(string? message, bool problem)
    {
        _message = message;
        _isProblem = problem;
        Raise(nameof(Message));
        Raise(nameof(IsProblem));
    }

    private void SayNotSaved() => Say(_settings.IsReadOnly ? SettingsText.ReadOnly : SettingsText.SaveFailed, problem: true);

    private void OnStateChanged() => _post(() =>
    {
        if (!_disposed)
            Say(_shortcut.State);
    });

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Island.OpenShortcutEnabled == e.Current.Island.OpenShortcutEnabled && e.Previous.Island.OpenShortcut == e.Current.Island.OpenShortcut)
            return;
        _post(() =>
        {
            if (_disposed)
                return;
            Text = _settings.Current.Island.OpenShortcut;
            Raise(nameof(Enabled));
            ((AsyncRelayCommand)ApplyCommand).NotifyCanExecuteChanged();
        });
    }

    private void OnFault(Exception ex)
    {
        _log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "settingswindow.shortcut.fault", "SettingsWindow", "shortcut", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
        _post(SayNotSaved);
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
