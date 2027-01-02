using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Lunar.Application.Abstractions.System;
using Lunar.Windows.Downloads;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Downloads;

/// <summary>BE-80: running downloads, read from files of the same shape as those of the browsers and of Steam. All names and numbers are made up.</summary>
public sealed class DownloadSourceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lunar-downloads-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static TimeSpan At(double seconds) => TimeSpan.FromHours(50) + TimeSpan.FromSeconds(seconds);

    private BrowserDownloads Browsers(params string[] folders) => new(() => folders.Length > 0 ? folders : [_folder]);

    private string Unfinished(string name, int length)
    {
        var path = Path.Combine(_folder, name + ".crdownload");
        File.WriteAllBytes(path, new byte[length]);
        return path;
    }

    private static void Grow(string path, int by)
    {
        using var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        file.Write(new byte[by]);
    }

    [Fact]
    public void ARunningDownloadHasItsSizeAndSpeed()
    {
        var path = Unfinished("a", 1000);
        using var log = new FakeLog(_folder, "Default");
        log.Put("one", path, total: 100_000);
        var source = Browsers();
        Assert.Null(source.Look(At(0))); // it may be a leftover
        Assert.True(source.IsBusy);
        for (var second = 1; second <= 4; second++)
        {
            Grow(path, 5000);
            source.Look(At(second));
        }

        Assert.Equal(new DownloadProgress(1, 21_000, 100_000, 5000, false, false), source.Look(At(4)));
    }

    [Fact]
    public void APauseIsToldApartAndGoesOn()
    {
        var path = Unfinished("a", 1000);
        using var log = new FakeLog(_folder, "Default");
        log.Put("one", path, 100_000);
        var source = Browsers();
        source.Look(At(0));
        Grow(path, 1000);
        source.Look(At(1));
        log.Put("one", path, 100_000, paused: true);
        Assert.Equal(new DownloadProgress(1, 2000, 100_000, 0, true, false), source.Look(At(2)));
        Assert.NotNull(source.Look(At(4000)));
        Assert.False(source.IsBusy); // nothing to watch closely
        log.Put("one", path, 100_000);
        Grow(path, 1000);
        var on = source.Look(At(4003))!;
        Assert.Equal((3000, false), (on.Done, on.IsPaused));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void FinishedCancelledAndFailedOnesLeave(int state)
    {
        var path = Unfinished("a", 1000);
        using var log = new FakeLog(_folder, "Default");
        log.Put("one", path, 100_000);
        var source = Browsers();
        source.Look(At(0));
        Grow(path, 1000);
        Assert.NotNull(source.Look(At(1)));
        log.Put("one", path, 100_000, state: state);
        Assert.Null(source.Look(At(2)));
        log.Put("one", path, 100_000);
        Grow(path, 1000);
        source.Look(At(3));
        log.Delete("one");
        Assert.Null(source.Look(At(4)));
        Assert.False(source.IsBusy);
    }

    [Fact]
    public void WhenTheFileIsGoneItIsNotShown()
    {
        var path = Unfinished("a", 1000);
        using var log = new FakeLog(_folder, "Default");
        log.Put("one", path, 100_000);
        var source = Browsers();
        source.Look(At(0));
        Grow(path, 1000);
        Assert.NotNull(source.Look(At(1)));
        File.Delete(path);
        Assert.Null(source.Look(At(2)));
    }

    [Fact]
    public void AnUnknownSizeStaysUnknownAlsoInASum()
    {
        var (one, two) = (Unfinished("a", 10), Unfinished("b", 10));
        using var first = new FakeLog(_folder, "Default");
        using var second = new FakeLog(_folder, "Profile 1");
        first.Put("one", one, 0);
        second.Put("one", two, 50_000); // the same number in another profile is another download
        var source = Browsers();
        source.Look(At(0));
        Grow(one, 1000);
        Grow(two, 2000);
        Assert.Equal(new DownloadProgress(2, 3020, null, 3000, false, false), source.Look(At(1)));
        first.Put("one", one, 20_000);
        Assert.Equal(70_000, source.Look(At(2))!.Total);
    }

    [Fact]
    public void WhatTheBrowserFetchesForItselfIsLeftOut()
    {
        var path = Unfinished("a", 1000);
        using var log = new FakeLog(_folder, "Default");
        log.Put("one", path, 100_000, ofTheBrowser: true);
        var source = Browsers();
        source.Look(At(0));
        Grow(path, 1000);
        Assert.Null(source.Look(At(1)));
    }

    [Fact]
    public void WithoutNewBytesItIsNotCalledRunning()
    {
        var path = Unfinished("a", 1000);
        using var log = new FakeLog(_folder, "Default");
        log.Put("one", path, 100_000);
        var source = Browsers();
        source.Look(At(0));
        Grow(path, 1000);
        source.Look(At(1));
        for (var second = 2; second < 60; second++)
            Assert.NotNull(source.Look(At(second)));
        Assert.Equal(0, source.Look(At(60))!.BytesPerSecond); // slow is said before it goes away
        Assert.Null(source.Look(At(61)));
        Assert.False(source.IsBusy);
        Grow(path, 1000);
        Assert.NotNull(source.Look(At(64)));
    }

    [Theory]
    [InlineData(@"\\server\share\a.crdownload")]
    [InlineData(@"\\?\C:\a.crdownload")]
    [InlineData("a.crdownload")]
    [InlineData(@"C:\a.exe")]
    public void OnlyUnfinishedFilesOnADriveOfThisPcAreOpened(string path)
    {
        using var log = new FakeLog(_folder, "Default");
        log.Put("one", path, 100);
        Dictionary<string, ChromiumDownload> found = [];
        Assert.True(new ChromiumDownloadLog(log.Path).Read(found));
        Assert.Empty(found);
    }

    [Fact]
    public void ALongLogIsReadAcrossItsBlocksAndAHalfWrittenEndLater()
    {
        var path = Unfinished("a", 1);
        using var log = new FakeLog(_folder, "Default");
        Dictionary<string, ChromiumDownload> found = [];
        var reader = new ChromiumDownloadLog(log.Path);
        for (var i = 0; i < 900; i++) // more than three blocks of 32 KB
        {
            log.Put("n" + (i % 7), path, 1000 + i);
            if (i % 50 == 0)
                Assert.True(reader.Read(found));
        }

        Assert.True(reader.Read(found));
        Assert.Equal(Enumerable.Range(893, 7).Select(i => 1000L + i), found.Values.Select(d => d.Total).Order());

        log.Put("late", path, 5, cutOff: 20);
        reader.Read(found);
        Assert.False(found.ContainsKey("21_download,late"));
        log.WriteTheRest();
        reader.Read(found);
        Assert.Equal(5, found["21_download,late"].Total);
    }

    [Fact]
    public void NonsenseIsLeftAlone()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "Default", "shared_proto_db")).FullName;
        var random = new Random(7);
        for (var i = 0; i < 300; i++)
        {
            var bytes = new byte[random.Next(0, 4000)];
            random.NextBytes(bytes);
            if (bytes.Length > 30 && i % 2 == 0) // a proper piece with nonsense in it
            {
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), (ushort)(bytes.Length - 7));
                bytes[6] = 1;
                bytes[19] = 1;
            }

            var file = Path.Combine(folder, i.ToString("000000", CultureInfo.InvariantCulture) + ".log");
            File.WriteAllBytes(file, bytes);
            Assert.True(new ChromiumDownloadLog(file).Read(new Dictionary<string, ChromiumDownload>()));
        }

        Assert.Null(Browsers().Look(At(0)));
    }

    [Fact]
    public void AnotherLogIsFoundAtOnceAndTheDownloadGoesOn()
    {
        var path = Unfinished("a", 1000);
        var source = Browsers();
        using (var log = new FakeLog(_folder, "Default"))
        {
            log.Put("one", path, 100_000);
            source.Look(At(0));
            Grow(path, 1000);
            source.Look(At(1));
        }

        File.Delete(Path.Combine(_folder, "Default", "shared_proto_db", "000003.log"));
        using var next = new FakeLog(_folder, "Default", "000005.log");
        Grow(path, 1000);
        Assert.NotNull(source.Look(At(2)));
        next.Put("one", path, 100_000, state: 1);
        Assert.Null(source.Look(At(3)));
    }

    // Steam.

    private static readonly DateTime Noon = new(2027, 1, 2, 12, 0, 0);

    private string SteamLog(params (int Second, string Text)[] lines)
    {
        var path = Path.Combine(_folder, "content_log.txt");
        using var file = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite));
        foreach (var (second, text) in lines)
            file.Write($"[{Noon.AddSeconds(second):yyyy-MM-dd HH:mm:ss}]  {text}\r\n");
        return path;
    }

    private const string Started = "AppID 10 update started : download 1000000/90000000, store 0/0, reuse 0/5, delta 0/6, stage 0/7 ";

    [Fact]
    public void SteamIsAddedUpFromItsSpeedsInBytes()
    {
        var path = SteamLog((0, Started), (0, "AppID 10 App update changed : Running Update,Downloading,Staging,"));
        var steam = new SteamDownloads(() => path);
        Assert.Equal(new DownloadProgress(1, 1_000_000, 90_000_000, null, false, false), steam.Look(Noon.AddSeconds(5)));
        SteamLog((10, "Current download rate: 8.000 Mbps")); // megabits: one million bytes a second
        Assert.Equal(new DownloadProgress(1, 11_000_000, 90_000_000, 1_000_000, false, true), steam.Look(Noon.AddSeconds(10)));
        Assert.Equal(21_000_000, steam.Look(Noon.AddSeconds(20))!.Done); // goes on until the next line
        SteamLog((70, "Current download rate: 0.800 Mbps"));
        Assert.Equal(21_000_000, steam.Look(Noon.AddSeconds(70))!.Done); // never back
        SteamLog((130, "Current download rate: 80.000 Mbps"));
        Assert.Equal(90_000_000, steam.Look(Noon.AddSeconds(131))!.Done); // never more than there is
    }

    [Theory]
    [InlineData("AppID 10 App update changed : Running Update,Committing,")]
    [InlineData("AppID 10 App update changed : Running Update,Verifying Staged,")]
    [InlineData("AppID 10 App update changed : Running Update,Downloading,Staging,Stopping,")]
    [InlineData("AppID 10 App update changed : None")]
    [InlineData("AppID 10 update canceled : Disabled (Suspended)")]
    [InlineData("AppID 10 finished update, 1 mounted depots (BuildID 1) : 1 (2), ")]
    public void AtTheEndSteamIsNotShown(string end)
    {
        var path = SteamLog((0, Started), (10, "Current download rate: 8.000 Mbps"), (11, "AppID 11 App update changed : None"), (12, "AppID 10 App update changed : Running Update,"));
        var steam = new SteamDownloads(() => path);
        Assert.NotNull(steam.Look(Noon.AddSeconds(12)));
        SteamLog((13, end));
        Assert.Null(steam.Look(Noon.AddSeconds(13)));
        Assert.False(steam.IsBusy);
    }

    [Fact]
    public void ADownloadOfAnEarlierDayIsNotShown()
    {
        var path = SteamLog((0, Started), (10, "Current download rate: 8.000 Mbps")); // and then Steam was ended
        var steam = new SteamDownloads(() => path);
        Assert.Null(steam.Look(Noon.AddHours(5)));
        Assert.False(steam.IsBusy);
    }

    [Fact]
    public void WithoutSteamOrWithANewLogNothingBreaks()
    {
        Assert.Null(new SteamDownloads(() => null).Look(Noon));
        Assert.Null(new SteamDownloads(() => Path.Combine(_folder, "none.txt")).Look(Noon));

        var path = SteamLog((0, Started), (10, "Current download rate: 8.000 Mbps"));
        var steam = new SteamDownloads(() => path);
        Assert.NotNull(steam.Look(Noon.AddSeconds(11)));
        File.Delete(path);
        SteamLog((12, "Current download rate: 8.000 Mbps")); // Steam began another log
        Assert.NotNull(steam.Look(Noon.AddSeconds(13)));
        File.WriteAllText(path, "no log at all\n[2027-01-02 12:00:14]  \n[");
        steam.Look(Noon.AddSeconds(14));
    }

    // ADR-0050: with what Windows counts for the Steam process.

    [Fact]
    public void WithTheCounterSteamIsToldEverySecond()
    {
        var path = SteamLog();
        long? counter = 500_000_000; // what Steam moved before
        var steam = new SteamDownloads(() => path, () => counter);
        Assert.Null(steam.Look(Noon.AddSeconds(-2)));
        counter += 4_000_000;
        SteamLog((0, Started)); // in the middle between two looks
        Assert.Equal(1_000_000 + 2_000_000, steam.Look(Noon.AddSeconds(2))!.Done); // what came before the start does not count
        counter += 6_000_000;
        var first = steam.Look(Noon.AddSeconds(3))!;
        Assert.Equal(9_000_000, first.Done);
        Assert.InRange(first.BytesPerSecond!.Value, 2_000_000, 6_000_000); // long before the log has a speed
        for (var second = 4; second <= 9; second++)
        {
            counter += 6_000_000;
            steam.Look(Noon.AddSeconds(second));
        }

        Assert.Equal(6_000_000, steam.Look(Noon.AddSeconds(9))!.BytesPerSecond!.Value, 1.0);
        for (var second = 10; second <= 14; second++)
            steam.Look(Noon.AddSeconds(second)); // nothing comes any more
        var still = steam.Look(Noon.AddSeconds(14))!;
        Assert.Equal((45_000_000, 0.0), (still.Done, still.BytesPerSecond));
        counter += 900_000_000;
        Assert.Equal(90_000_000, steam.Look(Noon.AddSeconds(15))!.Done); // never more than there is
        SteamLog((16, "AppID 10 App update changed : Running Update,Committing,"));
        Assert.Null(steam.Look(Noon.AddSeconds(16)));
    }

    [Fact]
    public void WhenLunarOrSteamBeginsInTheMiddleTheAmountGoesOn()
    {
        var path = SteamLog((0, Started), (10, "Current download rate: 8.000 Mbps")); // 11 MB then, 1 MB/s
        long? counter = 70_000_000;
        var steam = new SteamDownloads(() => path, () => counter);
        Assert.Equal(16_000_000, steam.Look(Noon.AddSeconds(15))!.Done);
        counter += 5_000_000;
        Assert.Equal(21_000_000, steam.Look(Noon.AddSeconds(16))!.Done);
        counter = 1_000; // another process
        Assert.Equal(21_000_000, steam.Look(Noon.AddSeconds(17))!.Done);
        counter = null;
        Assert.NotNull(steam.Look(Noon.AddSeconds(18))); // and it cannot be asked any more
    }

    [Theory]
    [InlineData(0)] // Steam moves its data uncounted
    [InlineData(5_000_000)] // something else is counted too
    public void ACounterThatCannotBeRightIsNotUsed(long perSecond)
    {
        var path = SteamLog((0, Started));
        var at = 0;
        var steam = new SteamDownloads(() => path, () => at * perSecond);
        for (; at <= 130; at++)
        {
            if (at is 10 or 70 or 130)
                SteamLog((at, "Current download rate: 8.000 Mbps")); // one million bytes a second
            steam.Look(Noon.AddSeconds(at));
        }

        Assert.Equal(1_000_000, steam.Look(Noon.AddSeconds(131))!.BytesPerSecond);
        if (perSecond == 0)
            Assert.Equal(90_000_000, steam.Look(Noon.AddSeconds(131))!.Done); // as the log alone says
    }

    [Fact]
    public async Task WindowsCountsWhatAProcessReceives()
    {
        var me = System.Diagnostics.Process.GetCurrentProcess();
        var name = Path.GetFileName(me.MainModule!.FileName);
        Assert.Null(SteamTransfer.Of(me.Id, "steam.exe")); // the number belongs to somebody else
        Assert.Null(SteamTransfer.Of(0, name));
        var before = SteamTransfer.Of(me.Id, name)!.Value;
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var client = new System.Net.Sockets.TcpClient();
        await client.ConnectAsync(System.Net.IPAddress.Loopback, ((System.Net.IPEndPoint)listener.LocalEndpoint).Port, TestContext.Current.CancellationToken);
        using var server = await listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
        listener.Stop();
        const int Size = 20_000_000;
        var sending = Task.Run(() => server.GetStream().Write(new byte[Size]), TestContext.Current.CancellationToken);
        await client.GetStream().ReadExactlyAsync(new byte[Size], TestContext.Current.CancellationToken);
        await sending;
        var counted = SteamTransfer.Of(me.Id, name)!.Value - before;
        Assert.InRange(counted, Size, Size + 2_000_000); // what this process sent itself is counted elsewhere
        SteamTransfer.Read(); // whether Steam runs or not
    }

    // Both, with the real timer.

    [Fact]
    public async Task ItLooksOnlyWhileAskedAndForgetsWhatIsTurnedOff()
    {
        var path = Unfinished("a", 1000);
        using var log = new FakeLog(_folder, "Default");
        log.Put("one", path, 100_000);
        var steam = Path.Combine(_folder, "content_log.txt");
        await File.WriteAllTextAsync(steam, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}]  {Started}\r\n", TestContext.Current.CancellationToken);
        var asked = 0;
        using var source = new WindowsDownloadSource(() =>
        {
            Interlocked.Increment(ref asked);
            return [_folder];
        }, () => steam, TimeProvider.System);
        var got = new System.Collections.Concurrent.ConcurrentQueue<DownloadReading>();
        source.Changed += got.Enqueue;
        source.Changed += _ => throw new InvalidOperationException("a handler that fails"); // others go on
        Assert.Equal(0, asked);

        Assert.True(source.Follow(true, true).IsSuccess);
        await Until(() => got.Any(r => r.Steam is not null));
        for (var i = 0; i < 12 && !got.Any(r => r.Browsers is not null); i++)
        {
            Grow(path, 1000);
            await Task.Delay(500, TestContext.Current.CancellationToken);
        }

        Assert.Contains(got, r => r is { Browsers: not null, Steam: not null });

        source.Pause();
        await Task.Delay(200, TestContext.Current.CancellationToken);
        var count = got.Count;
        Grow(path, 1000);
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        Assert.Equal(count, got.Count);

        got.Clear();
        source.Follow(false, true);
        await Until(() => !got.IsEmpty);
        Assert.All(got, r => Assert.Null(r.Browsers));

        source.Dispose();
        Assert.True(source.Follow(true, true).IsFailure);

        async Task Until(Func<bool> done)
        {
            for (var i = 0; i < 100 && !done(); i++)
                await Task.Delay(50, TestContext.Current.CancellationToken);
            Assert.True(done());
        }
    }

    /// <summary>
    /// A real browser: LUNAR_REAL_DOWNLOADS=&lt;folder with its profiles&gt; or "here" for the browsers and the Steam of this PC, and the seconds in
    /// LUNAR_REAL_SECONDS. Tells sizes and the cost only.
    /// </summary>
    [Fact]
    public async Task Real()
    {
        var folder = System.Environment.GetEnvironmentVariable("LUNAR_REAL_DOWNLOADS");
        if (string.IsNullOrEmpty(folder))
            Assert.Skip("Follows a real browser; set LUNAR_REAL_DOWNLOADS.");
        var seconds = double.Parse(System.Environment.GetEnvironmentVariable("LUNAR_REAL_SECONDS") ?? "20", CultureInfo.InvariantCulture);
        using var source = folder == "here" ? new WindowsDownloadSource() : new WindowsDownloadSource(() => [folder], () => null, TimeProvider.System);
        var output = TestContext.Current.TestOutputHelper!;
        source.Changed += r => output.WriteLine($"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()} {Tell(r.Browsers)}{(r.Steam is null ? "" : " steam " + Tell(r.Steam))}");
        source.Follow(true, true);
        var process = System.Diagnostics.Process.GetCurrentProcess();
        await Task.Delay(1500, TestContext.Current.CancellationToken); // the first look is the largest
        var before = process.TotalProcessorTime;
        await Task.Delay(TimeSpan.FromSeconds(seconds), TestContext.Current.CancellationToken);
        process.Refresh();
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"cost {(process.TotalProcessorTime - before).TotalSeconds / seconds / System.Environment.ProcessorCount * 100:0.000} % of the processor"));

        static string Tell(DownloadProgress? p) => p is null ? "none" : string.Create(CultureInfo.InvariantCulture, $"{p.Count} done {p.Done / 1048576.0:0.0} of {p.Total / 1048576.0:0.0} MB at {p.BytesPerSecond / 1048576.0:0.0} MB/s{(p.IsPaused ? " paused" : "")}");
    }

    /// <summary>Every download in the log of the Steam of this PC, added up by the product: LUNAR_REAL_STEAM=1. Tells numbers only.</summary>
    [Fact]
    public void RealSteamLog()
    {
        if (System.Environment.GetEnvironmentVariable("LUNAR_REAL_STEAM") != "1")
            Assert.Skip("Reads the log of the Steam of this PC; set LUNAR_REAL_STEAM=1.");
        var log = Path.Combine((string)Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null)!, "logs", "content_log.txt");
        var copy = Path.Combine(_folder, "content_log.txt");
        List<string> lines = [];
        using (var reader = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
        {
            while (reader.ReadLine() is { } line)
                lines.Add(line);
        }

        File.WriteAllText(copy, "");
        var steam = new SteamDownloads(() => copy);
        steam.Look(DateTime.Now);
        DownloadProgress? last = null;
        var (shown, long1, good, full) = (0, 0, 0, 0);
        DateTime began = default;
        using var file = new StreamWriter(new FileStream(copy, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
        foreach (var line in lines)
        {
            if (!line.StartsWith('[') || !DateTime.TryParseExact(line.AsSpan(1, Math.Min(19, line.Length - 1)), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
                continue;
            file.WriteLine(line);
            var now = steam.Look(at);
            if (now is not null && last is null)
                (began, shown) = (at, shown + 1);
            if (now is null && last is { Total: { } total } && (at - began).TotalMinutes >= 10 && line.Contains("Committing", StringComparison.Ordinal))
            {
                long1++;
                good += last.Done > total * 0.94 ? 1 : 0;
                full += last.Done == total ? 1 : 0;
            }

            last = now;
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"{shown} downloads shown; of {long1} finished ones of ten minutes or more {good} were at 94 % or more just before the end, {full} at 100 %");
        Assert.Null(last);
    }

    /// <summary>Writes a log as the browsers do.</summary>
    private sealed class FakeLog : IDisposable
    {
        private readonly FileStream _file;
        private byte[] _rest = [];

        public FakeLog(string userData, string profile, string name = "000003.log")
        {
            var folder = Directory.CreateDirectory(System.IO.Path.Combine(userData, profile, "shared_proto_db")).FullName;
            Path = System.IO.Path.Combine(folder, name);
            _file = new FileStream(Path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        }

        public string Path { get; }

        public void Dispose() => _file.Dispose();

        public void Put(string id, string path, long total, bool paused = false, int state = 0, bool ofTheBrowser = false, int cutOff = 0)
        {
            var characters = Encoding.Unicode.GetBytes(path);
            var pickle = new byte[8 + characters.Length];
            BinaryPrimitives.WriteInt32LittleEndian(pickle, 4 + characters.Length);
            BinaryPrimitives.WriteInt32LittleEndian(pickle.AsSpan(4), path.Length);
            characters.CopyTo(pickle, 8);
            byte[] progress = [.. Value(10, total), .. Bytes(13, pickle), .. Value(15, 1), .. Value(20, ofTheBrowser ? 1 : 0), .. Value(21, state), .. Value(24, paused ? 1 : 0)];
            byte[] value = Bytes(1, [.. Bytes(1, "x"u8), .. Bytes(4, progress)]);
            var key = Encoding.ASCII.GetBytes("21_download," + id);
            Write([1, .. Number((ulong)key.Length), .. key, .. Number((ulong)value.Length), .. value, 1, 3, .. "abc"u8, 1, 9], cutOff);
        }

        public void Delete(string id)
        {
            var key = Encoding.ASCII.GetBytes("21_download," + id);
            Write([0, .. Number((ulong)key.Length), .. key], 0);
        }

        public void WriteTheRest()
        {
            _file.Write(_rest);
            _file.Flush();
        }

        private void Write(byte[] records, int cutOff)
        {
            byte[] batch = [.. new byte[12], .. records];
            using var all = new MemoryStream();
            var at = 0;
            var first = true;
            do
            {
                var left = 32768 - (int)((_file.Position + all.Length) % 32768);
                if (left < 7)
                {
                    all.Write(new byte[left]);
                    continue;
                }

                var length = Math.Min(left - 7, batch.Length - at);
                var last = at + length == batch.Length;
                var header = new byte[7];
                BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), (ushort)length);
                header[6] = (byte)(first ? last ? 1 : 2 : last ? 4 : 3);
                all.Write(header);
                all.Write(batch.AsSpan(at, length));
                at += length;
                first = false;
            }
            while (at < batch.Length);
            var bytes = all.ToArray();
            _file.Write(bytes.AsSpan(..^cutOff));
            _file.Flush();
            _rest = bytes[^cutOff..];
        }

        private static byte[] Value(int number, long value) => value == 0 ? [] : [.. Number((ulong)number << 3), .. Number((ulong)value)];

        private static byte[] Bytes(int number, ReadOnlySpan<byte> bytes) => [.. Number(((ulong)number << 3) | 2), .. Number((ulong)bytes.Length), .. bytes];

        private static byte[] Number(ulong value)
        {
            List<byte> bytes = [];
            for (; value > 127; value >>= 7)
                bytes.Add((byte)(value | 128));
            bytes.Add((byte)value);
            return [.. bytes];
        }
    }
}
