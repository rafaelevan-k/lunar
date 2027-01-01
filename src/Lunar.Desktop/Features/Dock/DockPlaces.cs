using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lunar.Application.Dock;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Dock;

/// <summary>One place in the dock, a button. UI thread only.</summary>
internal abstract class DockPlace : INotifyPropertyChanged
{
    protected DockPlace(Action click) => ClickCommand = new RelayCommand(click);

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Shown beside the pointer.</summary>
    public abstract string Name { get; }

    /// <summary>What a screen reader says: the name and the state.</summary>
    public virtual string AccessibleName => Name;

    public ICommand ClickCommand { get; }

    /// <summary>Marked below the icon.</summary>
    public virtual bool IsOpen => false;

    /// <summary>Its window is in front.</summary>
    public virtual bool IsActive => false;

    protected void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

/// <summary>The Start menu of Windows.</summary>
internal sealed class StartPlace(Action click) : DockPlace(click)
{
    public override string Name => Strings.Get("Dock.Start");
}

/// <summary>The apps that have no room.</summary>
internal sealed class MorePlace(Action click) : DockPlace(click)
{
    public override string Name => Strings.Get("Dock.More");
}

/// <summary>An app, pinned or open.</summary>
internal sealed class AppPlace : DockPlace
{
    private string? _name;
    private bool _described;
    private ImageSource? _picture;

    public AppPlace(DockApp app, Action<AppPlace> click)
        : this(app, new Holder(), click)
    {
    }

    // The click needs this object, which does not exist yet when the base is made.
    private AppPlace(DockApp app, Holder self, Action<AppPlace> click)
        : base(() => click(self.Place!))
    {
        self.Place = this;
        App = app;
    }

    public DockApp App { get; private set; }

    public string Key => App.Key;

    /// <summary>Empty until Windows told it.</summary>
    public override string Name => _name ?? (_described ? Strings.Get("Dock.Missing") : string.Empty);

    public override string AccessibleName => App.Windows.Count switch
    {
        0 => Name,
        1 => Strings.Format("Dock.AppOpen", Name),
        var count => Strings.Format("Dock.AppWindows", Name, count)
    };

    public ImageSource? Picture => _picture;

    /// <summary>Instead of a picture, when there is none.</summary>
    public string Initial => !_described || _picture is not null ? string.Empty : _name is { Length: > 0 } name ? name[..1].ToUpperInvariant() : "?";

    public override bool IsOpen => App.IsOpen;

    public override bool IsActive => App.IsActive;

    public void Update(DockApp app)
    {
        App = app;
        Changed(null); // all of it: it is a handful of bindings
    }

    public void Describe(AppFace? face)
    {
        _described = true;
        _name = face?.Name;
        _picture = face?.Icon is { } icon ? Draw(icon) : null;
        Changed(null);
    }

    private static BitmapSource Draw(AppIcon icon)
    {
        var picture = BitmapSource.Create(icon.Width, icon.Height, 96, 96, PixelFormats.Pbgra32, null, icon.Pixels, icon.Width * 4);
        picture.Freeze();
        return picture;
    }

    private sealed class Holder
    {
        public AppPlace? Place { get; set; }
    }
}
