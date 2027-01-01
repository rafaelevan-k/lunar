using Lunar.Application.Abstractions.System;

namespace Lunar.Windows.Downloads;

/// <summary>
/// The running downloads of the Chromium browsers of this user (ADR-0049, BE-78). The browser notes the size and the unfinished file; how much is there is
/// the length of that file. Paths stay in memory and are never logged. One thread at a time.
/// </summary>
internal sealed class BrowserDownloads(Func<IEnumerable<string>> folders)
{
    private static readonly TimeSpan ListEvery = TimeSpan.FromSeconds(10);

    /// <summary>Without a new byte for this long it is not running, whatever the browser has noted: it was closed or has no connection.</summary>
    private static readonly TimeSpan Silence = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SpeedOver = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan New = TimeSpan.FromSeconds(5);

    private readonly Dictionary<string, Profile> _profiles = new(StringComparer.OrdinalIgnoreCase);
    private TimeSpan? _listed;

    /// <summary>Something runs, or may be about to.</summary>
    public bool IsBusy { get; private set; }

    /// <param name="now">From one clock that only goes forward.</param>
    public DownloadProgress? Look(TimeSpan now)
    {
        if (_listed is not { } listed || now - listed >= ListEvery)
            List(now);
        var gone = false;
        List<Seen> running = [];
        IsBusy = false;
        foreach (var profile in _profiles.Values)
        {
            foreach (var log in profile.Logs)
                gone |= !log.Read(profile.Noted);
            foreach (var old in profile.Seen.Keys.Except(profile.Noted.Keys).ToList())
                profile.Seen.Remove(old);
            foreach (var (id, noted) in profile.Noted)
            {
                if (!profile.Seen.TryGetValue(id, out var seen) || seen.Path != noted.Path)
                    profile.Seen[id] = seen = new Seen(noted.Path, now);
                if (seen.Look(noted, now))
                    running.Add(seen);
                IsBusy |= seen.IsBusy;
            }
        }

        if (gone)
            _listed = null; // the browser has begun another log
        if (running.Count == 0)
            return null;
        var speeds = running.Where(r => r.Speed is not null).ToList();
        return new DownloadProgress(running.Count, running.Sum(r => r.Done), running.TrueForAll(r => r.Total > 0) ? running.Sum(r => r.Total) : null,
            speeds.Count > 0 ? speeds.Sum(r => r.Speed) : null, running.TrueForAll(r => r.IsPaused), IsEstimate: false);
    }

    private void List(TimeSpan now)
    {
        _listed = now;
        HashSet<string> found = new(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders())
        {
            try
            {
                if (!Directory.Exists(folder))
                    continue;
                foreach (var profile in Directory.EnumerateDirectories(folder).Prepend(folder).Select(p => System.IO.Path.Combine(p, "shared_proto_db")).Where(Directory.Exists).ToList())
                {
                    found.Add(profile);
                    if (!_profiles.TryGetValue(profile, out var known))
                        _profiles[profile] = known = new Profile();
                    var logs = Directory.EnumerateFiles(profile, "*.log").Order(StringComparer.OrdinalIgnoreCase).ToList();
                    known.Logs = logs.ConvertAll(path => known.Logs.Find(log => log.Path == path) ?? new ChromiumDownloadLog(path));
                }
            }
            catch (Exception ex) when (LocalFile.IsExpected(ex))
            {
                // A folder that cannot be read has no downloads to show.
            }
        }

        foreach (var old in _profiles.Keys.Where(p => !found.Contains(p)).ToList())
            _profiles.Remove(old);
    }

    private sealed class Profile
    {
        public List<ChromiumDownloadLog> Logs { get; set; } = [];

        public Dictionary<string, ChromiumDownload> Noted { get; } = [];

        public Dictionary<string, Seen> Seen { get; } = [];
    }

    /// <summary>One unfinished file over time.</summary>
    private sealed class Seen(string path, TimeSpan first)
    {
        private readonly List<(TimeSpan At, long Length)> _lengths = [];
        private bool _grown;
        private readonly TimeSpan _first = first;
        private TimeSpan _alive = first;

        public string Path { get; } = path;

        public long Done { get; private set; }

        public long Total { get; private set; }

        public bool IsPaused { get; private set; }

        public double? Speed { get; private set; }

        public bool IsBusy { get; private set; }

        /// <summary>True when it runs or is paused. A leftover of an earlier day neither grows nor was seen growing, so it is not shown.</summary>
        public bool Look(ChromiumDownload noted, TimeSpan now)
        {
            var length = LocalFile.Length(Path);
            if (length < 0)
            {
                _lengths.Clear();
                IsBusy = now - _first < New;
                return false;
            }

            if (_lengths.Count > 0)
            {
                var last = _lengths[^1];
                if (length > last.Length)
                    (_grown, _alive) = (true, now);
                if (length < last.Length || now - last.At > New || (IsPaused && !noted.IsPaused))
                    _lengths.Clear();
            }

            if (noted.IsPaused)
                _alive = now;
            _lengths.Add((now, length));
            while (_lengths.Count > 2 && now - _lengths[1].At >= SpeedOver)
                _lengths.RemoveAt(0);
            var over = (now - _lengths[0].At).TotalSeconds;
            (Done, Total, IsPaused) = (noted.Total > 0 ? Math.Min(length, noted.Total) : length, noted.Total, noted.IsPaused);
            Speed = noted.IsPaused ? 0 : over >= 0.5 ? (length - _lengths[0].Length) / over : null;
            var running = now - _alive < Silence;
            IsBusy = running && !noted.IsPaused || now - _first < New;
            return _grown && running;
        }
    }
}
