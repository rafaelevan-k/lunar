namespace Lunar.Desktop.Shell;

/// <summary>What the collapsed island shows (ADR-0024).</summary>
public enum IslandActivity
{
    Eyes,
    Recording,
    FocusCountdown,

    /// <summary>Music or video plays: the thumbnail and sound bars (ADR-0026).</summary>
    MediaPlaying,

    /// <summary>The screen is being read and translated: "Translating…" with Cancel (ADR-0028).</summary>
    Translating,

    /// <summary>A notification from Windows (ADR-0045). Only ever the open island's card, never what the closed one shows.</summary>
    Notification
}

/// <summary>The one rule for what the collapsed island shows: a recording has controls that must stay reachable, so it wins.</summary>
public static class IslandActivitySelector
{
    public static IslandActivity Choose(bool recording, bool focusSession) => Choose(recording, focusSession, mediaPlaying: false);

    /// <summary>Recording, then the focus countdown, then music or video, then the eyes (ADR-0024, ADR-0026).</summary>
    public static IslandActivity Choose(bool recording, bool focusSession, bool mediaPlaying) => Choose(recording, translating: false, focusSession, mediaPlaying);

    /// <summary>Recording, then a translation in progress, then the focus countdown, then music or video, then the eyes (ADR-0024, ADR-0026, ADR-0028).</summary>
    public static IslandActivity Choose(bool recording, bool translating, bool focusSession, bool mediaPlaying) =>
        InOrder(recording, translating, focusSession, mediaPlaying).FirstOrDefault(IslandActivity.Eyes);

    /// <summary>The next activity in the same order, for the circle beside the pill (ADR-0037), or the eyes when at most one runs.</summary>
    public static IslandActivity ChooseSecond(bool recording, bool translating, bool focusSession, bool mediaPlaying) =>
        InOrder(recording, translating, focusSession, mediaPlaying).Skip(1).FirstOrDefault(IslandActivity.Eyes);

    private static IEnumerable<IslandActivity> InOrder(bool recording, bool translating, bool focusSession, bool mediaPlaying)
    {
        if (recording)
            yield return IslandActivity.Recording;
        if (translating)
            yield return IslandActivity.Translating;
        if (focusSession)
            yield return IslandActivity.FocusCountdown;
        if (mediaPlaying)
            yield return IslandActivity.MediaPlaying;
    }
}
