namespace Lunar.Windows.Media;

/// <summary>
/// Finds the real position of a player that only reports whole seconds (BE-66, ADR-0047). Apple Music is one: it says "21" from 21.00 to 21.99,
/// about once every 1.03 s, so the position taken as reported is up to a second behind the sound, half a second on average.
///
/// Each report says that the song began between one second earlier and exactly "moment minus position". Every further report narrows that span,
/// because the reports come slightly slower than the seconds pass. The start that is kept lies early in the span: a little early disturbs less than
/// late. A player counts as one of these only after two ticks of whole seconds, and never again once it reported a fraction, so players that report
/// exactly (Spotify, browsers) keep their own position.
///
/// Apple Music's own clock also runs behind what it plays, by the same <see cref="AppleMusicDelay"/> every time: that is added. Should a later
/// version report fractions, none of this applies any more.
///
/// One per session. Pure: no clock and no I/O. Not thread-safe; the service calls it under its gate.
/// </summary>
internal sealed class WholeSecondPositions
{
    /// <summary>Where in the remaining span the start is taken to be, from its early end.</summary>
    internal const double Share = 1.0 / 3;

    /// <summary>How far the clock of Apple Music is behind its sound, measured against the sound itself (docs/evidence/sprint-16/BE-66.md).</summary>
    internal static readonly TimeSpan AppleMusicDelay = TimeSpan.FromMilliseconds(900);

    private const string AppleMusic = "AppleInc.AppleMusicWin_";

    /// <summary>Reports are stamped a few milliseconds after the player made them.</summary>
    private static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(40);

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    /// <summary>A pause and a resume are noticed a moment after they happened.</summary>
    private static readonly TimeSpan PauseDoubt = TimeSpan.FromMilliseconds(150);

    private readonly TimeSpan _delay;
    private MediaSessionReading? _last;
    private bool _exact;
    private bool _wholeSeconds;
    private int _ticks;
    private bool _hasSpan;
    private bool _doubted;

    // While it plays: the moments between which the song was at zero.
    private DateTimeOffset _earliest;
    private DateTimeOffset _latest;

    // Where it stands while it does not play.
    private TimeSpan? _standsAt;

    /// <param name="sessionId">Whose reports these are: the id of the session starts with that of its app.</param>
    public WholeSecondPositions(string sessionId)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        _wholeSeconds = sessionId.StartsWith(AppleMusic, StringComparison.Ordinal);
        _delay = _wholeSeconds ? AppleMusicDelay : TimeSpan.Zero;
    }

    private DateTimeOffset Start => _earliest + ((_latest - _earliest) * Share);

    /// <summary>The reading with the position it most likely stands for; the same reading when the player needs no help.</summary>
    /// <param name="reading">What Windows reported.</param>
    /// <param name="now">The moment of the read: a change of state carries no moment of its own.</param>
    public MediaSessionReading Correct(MediaSessionReading reading, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (_exact || reading.PositionStamp is not { } stamp || MediaSnapshotMapper.DurationOf(reading) is null)
            return reading;

        var position = reading.Position - reading.Start;
        if (position.Ticks % TimeSpan.TicksPerSecond != 0)
        {
            _exact = true;
            return reading;
        }

        if (_last is { } last && (last.Title != reading.Title || last.Artist != reading.Artist || last.End != reading.End))
        {
            _hasSpan = _doubted = false;
            _standsAt = null;
            _last = null;
        }

        var isNew = _last is null || _last.PositionStamp != stamp || _last.Position != reading.Position;
        if (reading.Status != GsmtcStatus.Playing)
            Stand(position, now, isNew);
        else if (_standsAt is { } stoodAt)
            GoOn(stoodAt, isNew ? stamp : now);
        else if (isNew)
            Tick(position, stamp);
        _last = reading;

        if (!_wholeSeconds || (_standsAt is null && !_hasSpan))
            return reading;
        var real = (_standsAt ?? stamp - Start) + _delay;
        return reading with { Position = reading.Start + (real < TimeSpan.Zero ? TimeSpan.Zero : real) };
    }

    private void Tick(TimeSpan position, DateTimeOffset stamp)
    {
        if (!_wholeSeconds && _last is { Status: GsmtcStatus.Playing } last)
        {
            var step = position - (last.Position - last.Start);
            _wholeSeconds = step > TimeSpan.Zero && step <= 3 * Second && ++_ticks >= 2;
        }

        var earliest = stamp - position - Second;
        var latest = stamp - position;
        if (!_hasSpan)
        {
            Begin(earliest, latest);
            return;
        }

        var from = earliest > _earliest ? earliest : _earliest;
        var to = latest < _latest ? latest : _latest;
        if (from - to <= Slack)
        {
            _earliest = from < to ? from : to;
            _latest = from < to ? to : from;
            _doubted = false;
        }
        else if (_doubted || from - to > Second)
        {
            Begin(earliest, latest); // moved, or it stood still for a moment and two reports say so
        }
        else
        {
            _doubted = true; // one odd report
        }
    }

    private void Begin(DateTimeOffset earliest, DateTimeOffset latest)
    {
        _earliest = earliest;
        _latest = latest;
        _hasSpan = true;
        _doubted = false;
    }

    private void Stand(TimeSpan position, DateTimeOffset now, bool isNew)
    {
        if (_standsAt is null && !_hasSpan)
            return;
        var at = _standsAt ?? now - Start;
        var end = position + Second - TimeSpan.FromMilliseconds(1);
        if (isNew && at < position)
            at = position;
        else if (isNew && at > end)
            at = at - end > Second ? position + (Second * Share) : end;
        _standsAt = at;
    }

    // It goes on from where it stood. The report that comes with it is rounded up, so nothing is learned from it.
    private void GoOn(TimeSpan stoodAt, DateTimeOffset moment)
    {
        var start = moment - stoodAt;
        _earliest = start - PauseDoubt;
        _latest = start + (2 * PauseDoubt);
        _hasSpan = true;
        _doubted = false;
        _standsAt = null;
    }
}
