using System.ComponentModel;
using System.Windows.Input;
using Lunar.Desktop.Features.Settings;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Introduction;

/// <summary>
/// The first-run introduction (ADR-0039): three steps, one at a time. The words follow the settings in use, so nothing is promised that is turned
/// off, and the choices in the last step are the ones of the Settings window. Use on the UI thread.
/// </summary>
public sealed class IntroductionViewModel : INotifyPropertyChanged, IDisposable
{
    internal const int Steps = 3;

    private readonly Func<string?> _shortcut;
    private readonly RelayCommand _back;

    /// <param name="settings">The choices of the last step; disposed with this view model.</param>
    /// <param name="shortcut">The keys that open the island, or null while they do not work.</param>
    public IntroductionViewModel(SettingsViewModel settings, Func<string?> shortcut)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(shortcut);
        Settings = settings;
        _shortcut = shortcut;
        NextCommand = new RelayCommand(Next);
        BackCommand = _back = new RelayCommand(Back, () => CanGoBack);
        SkipCommand = new RelayCommand(() => Finished?.Invoke());
        Settings.PropertyChanged += OnSettingsChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Done or Skip was pressed: the window closes.</summary>
    internal event Action? Finished;

    /// <summary>Another step is shown.</summary>
    internal event Action? StepChanged;

    public SettingsViewModel Settings { get; }

    /// <summary>0, 1 or 2.</summary>
    public int Step { get; private set; }

    public bool IsLast => Step == Steps - 1;

    public bool CanGoBack => Step > 0;

    public string StepText => Strings.Format("Intro.Step", Step + 1, Steps);

    public string Heading => Step switch
    {
        0 => Strings.Get("Intro.OpenHeading"),
        1 => Strings.Get("Intro.ShowsHeading"),
        _ => Strings.Get("Intro.LookHeading")
    };

    public IReadOnlyList<string> Lines => Step switch
    {
        0 =>
        [
            Strings.Get("Intro.Open"),
            Strings.Get(Settings.AutoCollapse ? "Intro.CloseOutside" : "Intro.CloseInside"),
            Strings.Get("Intro.Tray")
        ],
        1 =>
        [
            Strings.Get("Intro.Shows"),
            Strings.Get("Intro.Drop"),
            _shortcut() is { } keys ? Strings.Format("Intro.Shortcut", keys) : Strings.Get("Intro.NoShortcut")
        ],
        _ => [Strings.Get("Intro.Later")]
    };

    public string NextLabel => Strings.Get(IsLast ? "Intro.Done" : "Intro.Next");

    /// <summary>The picture: something is playing in the closed island.</summary>
    public bool ShowsActivity => Step == 1;

    /// <summary>The picture: the eyes, unless the user wants none.</summary>
    public bool ShowsEyes => !ShowsActivity && !Settings.EyesNever;

    /// <summary>The picture: the Notch hangs from the top edge.</summary>
    public bool IsNotch => Settings.OffsetIgnored;

    public ICommand NextCommand { get; }

    public ICommand BackCommand { get; }

    public ICommand SkipCommand { get; }

    public void Dispose()
    {
        Settings.PropertyChanged -= OnSettingsChanged;
        Settings.Dispose();
    }

    private void Next()
    {
        if (IsLast)
            Finished?.Invoke();
        else
            Go(Step + 1);
    }

    private void Back()
    {
        if (CanGoBack)
            Go(Step - 1);
    }

    private void Go(int step)
    {
        Step = step;
        RaiseAll();
        _back.NotifyCanExecuteChanged();
        StepChanged?.Invoke();
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e) => RaiseAll();

    private void RaiseAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
