using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Lunar.Application.Abstractions.System;

namespace Lunar.Windows.Downloads;

/// <summary>
/// The running download of Steam (ADR-0049, ADR-0050). Its own log tells at once when a download begins and ends and how much there is to download, but the
/// speed only once a minute. So what has come since is counted with <paramref name="transferred"/>; without that, or when it cannot be right, it is added
/// up from the speeds in the log. Only sizes are kept. One thread at a time.
/// </summary>
/// <param name="transferred">How much Steam has received over the network since it began, in bytes.</param>
internal sealed partial class SteamDownloads(Func<string?> findLog, Func<long?>? transferred = null)
{
    private const int FirstRead = 1024 * 1024;

    /// <summary>Steam writes at least once a minute while it downloads.</summary>
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(150);
    private static readonly TimeSpan Ahead = TimeSpan.FromSeconds(75);

    private string? _path;
    private long? _at;
    private Running? _running;
    private DateTime _lastLine;
    private readonly TransferHistory _counted = new();

    public bool IsBusy { get; private set; }

    /// <param name="now">In local time, as Steam writes it.</param>
    public DownloadProgress? Look(DateTime now)
    {
        Count(now);
        _path ??= findLog();
        if (_path is not null)
            ReadNew(_path);
        IsBusy = _running is not null && now - _lastLine < Silence;
        if (!IsBusy || _running is not { } running)
            return null;
        var speed = running.Speed;
        var done = running.Added(now);
        if (_counted.Last is { } count && running.IsCountable)
        {
            running.From ??= (count, done); // Lunar began while it was running
            done = running.From.Value.Done + (count - running.From.Value.Count);
            speed = _counted.Speed() ?? speed;
        }

        // Never back and never beyond the total.
        running.Shown = Math.Max(running.Shown, (long)Math.Min(running.Total, done));
        return new DownloadProgress(1, running.Shown, running.Total, speed, IsPaused: false, IsEstimate: speed is not null);
    }

    private void Count(DateTime now)
    {
        if (transferred?.Invoke() is not { } count)
            _counted.Clear();
        else if (_counted.Add(now, count))
            return;
        if (_running is not null)
            _running.From = null; // from here on again
    }

    private void ReadNew(string path)
    {
        try
        {
            using var file = LocalFile.Open(path);
            var length = file.Length;
            var skipping = false;
            if (_at is not { } at || length < at)
            {
                at = Math.Max(0, length - FirstRead);
                skipping = at > 0;
            }

            if (length == at)
            {
                _at = at;
                return;
            }

            file.Position = at = Math.Max(at, length - FirstRead);
            var bytes = new byte[length - at];
            bytes = bytes[..file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false)];
            var end = Array.LastIndexOf(bytes, (byte)'\n') + 1; // the rest is not written to its end yet
            _at = at + end;
            var lines = Encoding.UTF8.GetString(bytes, 0, end).Split('\n');
            foreach (var line in skipping ? lines.Skip(1) : lines)
                Take(line);
        }
        catch (Exception ex) when (LocalFile.IsExpected(ex))
        {
            _running = null;
            _path = null; // look for it again
            _at = null;
        }
    }

    private void Take(string line)
    {
        if (line.Length < 22 || line[0] != '[' || !DateTime.TryParseExact(line.AsSpan(1, 19), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            return;
        _lastLine = at;
        var text = line.AsSpan(21).Trim();
        if (text.StartsWith("Current download rate:"))
        {
            if (_running is { } running && Rate().Match(line) is { Success: true } rate && double.TryParse(rate.Groups[1].ValueSpan, CultureInfo.InvariantCulture, out var megabits))
                Go(running, at, megabits * 1_000_000 / 8);
            return;
        }

        if (!text.StartsWith("AppID "))
            return;
        if (Started().Match(line) is { Success: true } started)
        {
            _running = long.TryParse(started.Groups[2].ValueSpan, CultureInfo.InvariantCulture, out var done) && long.TryParse(started.Groups[3].ValueSpan, CultureInfo.InvariantCulture, out var total) && done < total
                ? new Running(started.Groups[1].Value, done, total, at) { From = _counted.At(at) is { } count ? (count, done) : null }
                : null;
            return;
        }

        // Writing it to its place, stopped, put off or taken back: nothing is downloaded any more.
        if (_running is not null && text[6..].StartsWith(_running.App + " ") && Ended().IsMatch(line))
            _running = null;
    }

    // The log is right about a whole minute. When the count is far from it, Steam moves its data in a way that is not counted, or something else is.
    private void Go(Running running, DateTime at, double speed)
    {
        var count = _counted.At(at);
        if (count is not null && running.AtLine is { } before && (at - running.At).TotalSeconds >= 30)
        {
            var (told, counted) = (speed * (at - running.At).TotalSeconds, count.Value - before);
            if (told > 10_000_000)
                running.IsCountable = counted > told * 0.6 && counted < told * 1.8;
        }

        running.Go(at, speed);
        running.AtLine = count;
    }

    [GeneratedRegex(@"rate: ([\d.]+) Mbps")]
    private static partial Regex Rate();

    [GeneratedRegex(@"AppID (\d+) update started : download (\d+)/(\d+)")]
    private static partial Regex Started();

    [GeneratedRegex(@"Committing|: None|Stopping|update canceled|finished update|starting commit|Suspended|Verifying Staged")]
    private static partial Regex Ended();

    private sealed class Running(string app, long done, long total, DateTime at)
    {
        public string App { get; } = app;

        public long Total { get; } = total;

        public double Done { get; private set; } = done;

        public DateTime At { get; private set; } = at;

        public double? Speed { get; private set; }

        public long Shown { get; set; } = done;

        /// <summary>What was there at one moment, and what the counter showed then.</summary>
        public (long Count, double Done)? From { get; set; }

        /// <summary>What the counter showed at the last line with a speed.</summary>
        public long? AtLine { get; set; }

        public bool IsCountable { get; set; } = true;

        /// <summary>From the log alone: between two lines it goes on as fast as in the last minute.</summary>
        public double Added(DateTime now) => Done + ((Speed ?? 0) * Math.Clamp((now - At).TotalSeconds, 0, Ahead.TotalSeconds));

        public void Go(DateTime now, double bytesPerSecond)
        {
            Done = Math.Min(Total, Done + (bytesPerSecond * Math.Max(0, (now - At).TotalSeconds)));
            (At, Speed) = (now, bytesPerSecond);
        }
    }
}
