using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.System;
using Lunar.Domain.Shared;
using Microsoft.Win32;

namespace Lunar.Windows.Downloads;

/// <summary><see cref="IDownloadSource"/> over what the browsers and Steam write down themselves. Nothing is installed in them, changed or asked over the network.</summary>
public sealed class WindowsDownloadSource : IDownloadSource
{
    private static readonly TimeSpan Busy = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(1.5);

    private readonly Func<IEnumerable<string>> _browsers;
    private readonly Func<string?> _steam;
    private readonly Func<long?>? _steamTransfer;
    private readonly TimeProvider _time;
    private readonly IDiagnosticLog? _log;
    private readonly Lock _gate = new(); // which reader is the current one
    private readonly Lock _looking = new(); // one look at a time; the two below belong to it
    private BrowserDownloads? _fromBrowsers;
    private SteamDownloads? _fromSteam;
    private Reader? _reader;
    private bool _disposed;

    public WindowsDownloadSource(IDiagnosticLog? log = null)
        : this(BrowserFolders, SteamLog, TimeProvider.System, log, SteamTransfer.Read)
    {
    }

    internal WindowsDownloadSource(Func<IEnumerable<string>> browsers, Func<string?> steam, TimeProvider time, IDiagnosticLog? log = null, Func<long?>? steamTransfer = null)
    {
        _steamTransfer = steamTransfer;
        _browsers = browsers;
        _steam = steam;
        _time = time;
        _log = log;
    }

    public event Action<DownloadReading>? Changed;

    public Result Follow(bool browsers, bool steam)
    {
        lock (_gate)
        {
            if (_disposed)
                return Result.Failure(new OperationError(ErrorCode.InvalidInput, "The reading of downloads is closed."));
            _reader?.Dispose();
            _reader = new Reader(this, browsers, steam);
            return Result.Success();
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            _reader?.Dispose();
            _reader = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
            _disposed = true;
        Pause();
    }

    /// <summary>The folders with the profiles of the Chromium browsers, whether they are there or not.</summary>
    private static IEnumerable<string> BrowserFolders()
    {
        var local = global::System.Environment.GetFolderPath(global::System.Environment.SpecialFolder.LocalApplicationData);
        foreach (var browser in new[] { @"Google\Chrome", @"Google\Chrome Beta", @"Google\Chrome Dev", @"Google\Chrome SxS", @"Microsoft\Edge", @"Microsoft\Edge Beta", @"Microsoft\Edge Dev", @"BraveSoftware\Brave-Browser", "Vivaldi", "Chromium" })
            yield return Path.Combine(local, browser, "User Data");
        var roaming = global::System.Environment.GetFolderPath(global::System.Environment.SpecialFolder.ApplicationData);
        foreach (var opera in new[] { "Opera Stable", "Opera GX Stable" })
            yield return Path.Combine(roaming, "Opera Software", opera);
    }

    private static string? SteamLog()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return key?.GetValue("SteamPath") is string { Length: > 0 } folder && LocalFile.IsOnADrive(folder) ? Path.Combine(folder, "logs", "content_log.txt") : null;
        }
        catch (Exception ex) when (LocalFile.IsExpected(ex))
        {
            return null;
        }
    }

    // True when something runs.
    private (DownloadReading Reading, bool Busy) Look(bool browsers, bool steam)
    {
        _fromBrowsers = browsers ? _fromBrowsers ?? new BrowserDownloads(_browsers) : null;
        _fromSteam = steam ? _fromSteam ?? new SteamDownloads(_steam, _steamTransfer) : null;
        var reading = new DownloadReading(_fromBrowsers?.Look(_time.GetElapsedTime(0)), _fromSteam?.Look(_time.GetLocalNow().DateTime));
        return (reading, _fromBrowsers?.IsBusy == true || _fromSteam?.IsBusy == true);
    }

    private void Raise(Reader from, DownloadReading reading)
    {
        lock (_gate)
        {
            if (_reader != from)
                return;
        }

        try
        {
            Changed?.Invoke(reading);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "downloads.handler.failed", "Downloads", "Notify", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
        }
    }

    /// <summary>From one <see cref="Follow"/> to the next. Everything is read on the timer's threads.</summary>
    private sealed class Reader : IDisposable
    {
        private readonly WindowsDownloadSource _owner;
        private readonly bool _browsers;
        private readonly bool _steam;
        private readonly ITimer _timer;
        private DownloadReading? _last;
        private volatile bool _ended;

        public Reader(WindowsDownloadSource owner, bool browsers, bool steam)
        {
            (_owner, _browsers, _steam) = (owner, browsers, steam);
            _timer = owner._time.CreateTimer(static state => ((Reader)state!).Look(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _timer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }

        public void Dispose()
        {
            _ended = true;
            _timer.Dispose();
        }

        private void Look()
        {
            lock (_owner._looking)
            {
                if (_ended)
                    return;
                var busy = false;
                try
                {
                    (var reading, busy) = _owner.Look(_browsers, _steam);
                    if (reading != _last)
                    {
                        _last = reading;
                        _owner.Raise(this, reading);
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _owner._log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "downloads.read.failed", "Downloads", "Read", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
                }

                if (_browsers || _steam)
                    _timer.Change(busy ? Busy : Idle, Timeout.InfiniteTimeSpan); // harmless after disposal
            }
        }
    }
}
