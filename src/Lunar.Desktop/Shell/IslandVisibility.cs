using System.ComponentModel;

namespace Lunar.Desktop.Shell;

/// <summary>Why the island may not be on screen.</summary>
internal enum HideReason
{
    /// <summary>Windows duplicates the screen (ADR-0029). Nothing brings the island back meanwhile.</summary>
    Duplicated,

    /// <summary>An app fills the island's display (ADR-0031). The user can still open the island on purpose.</summary>
    Fullscreen
}

/// <summary>
/// The one owner of whether the island is on screen (ADR-0031 §5). It keeps the reasons to hide; the island is visible only when there is none,
/// so one reason ending never brings the island back while another still holds. Only the window is hidden: recording, Pomodoro and media go on.
/// UI thread only.
/// </summary>
internal sealed class IslandVisibility(IIslandVisibility island)
{
    private readonly HashSet<HideReason> _reasons = [];
    private bool _started;

    /// <summary>A reason to hide holds, even while the user has opened the island on purpose. Lunar's own pop-ups wait for this.</summary>
    public bool HasReason => _reasons.Count > 0;

    /// <summary>The user opened the island over a full-screen app; it hides again when it closes.</summary>
    public bool IsOpenedByUser { get; private set; }

    /// <summary>The island is not on screen.</summary>
    public bool IsHidden => HasReason && !IsOpenedByUser;

    /// <summary>The reasons changed.</summary>
    public event Action? Changed;

    /// <summary>The island that the user had opened over a full-screen app has closed; whether the app still is full screen should be asked again.</summary>
    public event Action? UserClosed;

    public bool Has(HideReason reason) => _reasons.Contains(reason);

    /// <summary>Shows the island for the first time, unless a reason was already set.</summary>
    public void Start()
    {
        if (_started)
            return;
        _started = true;
        if (!HasReason)
            island.Show();
    }

    /// <summary>Adds or removes a reason. A reason that starts closes the panel first, so the island never comes back open.</summary>
    public void Set(HideReason reason, bool holds)
    {
        if (holds == _reasons.Contains(reason))
            return;

        var wasHidden = IsHidden;
        if (holds)
        {
            _reasons.Add(reason);
            IsOpenedByUser = false; // a new reason ends what the user opened before it
        }
        else
        {
            _reasons.Remove(reason);
            if (!HasReason)
                IsOpenedByUser = false;
        }

        if (_started && IsHidden != wasHidden)
        {
            if (IsHidden)
                Hide();
            else
                island.Show();
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// The user asks for the island (tray, second launch, shortcut). Over a full-screen app it is shown until it closes again. False while the
    /// screen is duplicated: then it must not be opened.
    /// </summary>
    public bool OpenForUser()
    {
        if (Has(HideReason.Duplicated))
            return false;
        if (IsHidden)
        {
            IsOpenedByUser = true;
            island.Show();
        }

        return true;
    }

    /// <summary>Hides the island again when what the user opened over a full-screen app has closed.</summary>
    public void Follow(IslandViewModel viewModel) => viewModel.PropertyChanged += (_, e) =>
    {
        if (e.PropertyName == nameof(IslandViewModel.IsExpandedLayout) && !viewModel.IsExpandedLayout)
            Closed();
    };

    internal void Closed()
    {
        if (!IsOpenedByUser)
            return;
        IsOpenedByUser = false;
        if (IsHidden)
            Hide();
        UserClosed?.Invoke();
    }

    /// <summary>The view one hider has of the island: its Hide and Show only set and clear its own reason.</summary>
    public IIslandVisibility For(HideReason reason) => new OneReason(this, island, reason);

    private void Hide()
    {
        if (island.IsOpen)
            island.Collapse();
        island.Hide();
    }

    private sealed class OneReason(IslandVisibility owner, IIslandVisibility island, HideReason reason) : IIslandVisibility
    {
        public bool IsOpen => island.IsOpen;

        public void Collapse() => island.Collapse();

        public void Hide() => owner.Set(reason, true);

        public void Show() => owner.Set(reason, false);
    }
}
