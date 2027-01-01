using System.ComponentModel;
using Lunar.Application.Lyrics;
using Lunar.Desktop.Resources;

namespace Lunar.Desktop.Features.MediaControls;

/// <summary>One line in the lyrics panel (FE-62).</summary>
public sealed class LyricsLine : INotifyPropertyChanged
{
    private bool _isSung;

    public LyricsLine(LyricLine line, bool isTimed)
    {
        ArgumentNullException.ThrowIfNull(line);
        At = line.At;
        IsTimed = isTimed;
        var isPause = line.Text.Length == 0;
        // A pause in a timed song is a line of its own; between verses without times it is just a gap.
        Text = !isPause ? line.Text : isTimed ? "♪" : " ";
        Name = isPause ? Strings.Get("Lyrics.Pause") : line.Text;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public TimeSpan At { get; }

    public bool IsTimed { get; }

    /// <summary>What is shown.</summary>
    public string Text { get; }

    /// <summary>What a screen reader says: the words, or that there are none.</summary>
    public string Name { get; }

    /// <summary>True while this line is sung. A screen reader is not told about each change: it would talk over the song.</summary>
    public bool IsSung
    {
        get => _isSung;
        internal set
        {
            if (_isSung == value)
                return;
            _isSung = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSung)));
        }
    }

    public override string ToString() => nameof(LyricsLine);
}
