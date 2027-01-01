using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

namespace Lunar.Windows.Spike.Dock;

/// <summary>
/// BE-78: how far the downloads of a Chromium browser are. The browser notes each running download in the small database "shared_proto_db" of the profile:
/// the total, the path of the unfinished file and whether it is paused. How much is there is the length of that file. Only sizes are written.
/// </summary>
internal static class DownloadProbe
{
    /// <param name="userData">The folder that holds the profiles of the browser.</param>
    internal static void Watch(string userData, int seconds, int everyMilliseconds)
    {
        var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var all = Stopwatch.StartNew();
        List<double> costs = [];
        Dictionary<string, (long Done, double At)> last = [];
        Dictionary<string, long> lengths = [];
        Dictionary<string, Entry> entries = [];
        while (all.Elapsed.TotalSeconds < seconds)
        {
            var clock = Stopwatch.StartNew();
            var line = new StringBuilder();
            foreach (var log in Directory.EnumerateDirectories(userData).Select(d => Path.Combine(d, "shared_proto_db")).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.log")))
            {
                var size = Length(log);
                if (size <= 0 || lengths.GetValueOrDefault(log) == size)
                    continue;
                lengths[log] = size;
                try
                {
                    Read(Bytes(log), entries);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or IndexOutOfRangeException or ArgumentException)
                {
                    line.Append(" unreadable:" + error.GetType().Name);
                }
            }

            foreach (var (id, entry) in entries)
            {
                if (entry.OfTheBrowser || !entry.Path.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase) || Length(entry.Path) is var length && length < 0)
                    continue;
                length = Length(entry.Path);
                var now = all.Elapsed.TotalSeconds;
                var speed = last.TryGetValue(id, out var before) ? (length - before.Done) / (now - before.At) / 1e6 : 0;
                last[id] = (length, now);
                line.Append(System.Globalization.CultureInfo.InvariantCulture, $" [total={entry.Total} noted={entry.Received} file={length} state={entry.State} paused={entry.Paused} {speed:0.0} MB/s]");
            }

            costs.Add(clock.Elapsed.TotalMilliseconds);
            Console.WriteLine($"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}{line}");
            Thread.Sleep(everyMilliseconds);
        }

        process.Refresh();
        costs.Sort();
        Console.WriteLine($"{lengths.Count} profiles with {lengths.Values.Sum() / 1024} KB, cost: median {costs[costs.Count / 2]:0.00} ms, max {costs[^1]:0.00} ms, {(process.TotalProcessorTime - cpu).TotalSeconds / all.Elapsed.TotalSeconds / Environment.ProcessorCount * 100:0.000} % of the whole processor");
    }

    private sealed record Entry(long Total, long Received, string Path, bool OfTheBrowser, long State, bool Paused);

    private static byte[] Bytes(string path)
    {
        using var file = Open(path);
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }

    private static long Length(string path)
    {
        try
        {
            using var file = Open(path);
            return file.Length;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return -1;
        }
    }

    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    // A LevelDB log: blocks of 32 KB with pieces of batches; a batch has puts and deletes.
    private static void Read(byte[] log, Dictionary<string, Entry> entries)
    {
        var at = 0;
        List<byte> pieces = [];
        while (at + 7 <= log.Length)
        {
            if (32768 - at % 32768 < 7)
            {
                at += 32768 - at % 32768;
                continue;
            }

            int length = BinaryPrimitives.ReadUInt16LittleEndian(log.AsSpan(at + 4));
            var kind = log[at + 6];
            if (kind is 0 or > 4 || at + 7 + length > log.Length)
                break;
            if (kind is 1 or 2)
                pieces.Clear();
            pieces.AddRange(log.AsSpan(at + 7, length));
            at += 7 + length;
            if (kind is 1 or 4)
                Batch([.. pieces], entries);
        }
    }

    private static void Batch(byte[] batch, Dictionary<string, Entry> entries)
    {
        var at = 12;
        while (at < batch.Length)
        {
            var put = batch[at++] == 1;
            var key = Encoding.ASCII.GetString(Take(batch, ref at));
            var value = put ? Take(batch, ref at) : default;
            if (!key.StartsWith("21_download,", StringComparison.Ordinal))
                continue;
            if (!put)
                entries.Remove(key);
            else if (Message(Message(value).Find(f => f.Number == 1).Bytes).Find(f => f.Number == 4).Bytes is { Length: > 0 } progress)
                entries[key] = Parse(Message(progress));
        }
    }

    private static Entry Parse(List<Field> fields)
    {
        long Value(int number) => fields.Find(f => f.Number == number).Value;
        var path = fields.Find(f => f.Number == 13).Bytes ?? [];
        var characters = path.Length >= 8 ? BinaryPrimitives.ReadInt32LittleEndian(path.AsSpan(4)) : 0;
        return new(Value(10), Value(15), characters > 0 && 8 + characters * 2 <= path.Length ? Encoding.Unicode.GetString(path, 8, characters * 2) : "", Value(20) != 0, Value(21), Value(24) != 0);
    }

    private readonly record struct Field(int Number, long Value, byte[]? Bytes);

    private static List<Field> Message(ReadOnlySpan<byte> bytes)
    {
        List<Field> fields = [];
        var at = 0;
        while (at < bytes.Length)
        {
            var tag = Number(bytes, ref at);
            switch (tag & 7)
            {
                case 0:
                    fields.Add(new((int)(tag >> 3), (long)Number(bytes, ref at), null));
                    break;
                case 1:
                    at += 8;
                    break;
                case 2:
                    fields.Add(new((int)(tag >> 3), 0, Take(bytes, ref at).ToArray()));
                    break;
                case 5:
                    at += 4;
                    break;
                default:
                    return fields;
            }
        }

        return fields;
    }

    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> bytes, ref int at)
    {
        var length = (int)Number(bytes, ref at);
        var taken = bytes.Slice(at, length);
        at += length;
        return taken;
    }

    private static ulong Number(ReadOnlySpan<byte> bytes, ref int at)
    {
        ulong value = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            var next = bytes[at++];
            value |= (ulong)(next & 127) << shift;
            if (next < 128)
                break;
        }

        return value;
    }
}
