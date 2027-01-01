using System.Buffers.Binary;
using System.Text;

namespace Lunar.Windows.Downloads;

/// <summary>An unfinished download as the browser notes it.</summary>
/// <param name="Total">In bytes; 0 when the server did not tell it.</param>
/// <param name="Path">The unfinished file.</param>
internal sealed record ChromiumDownload(long Total, string Path, bool IsPaused);

/// <summary>
/// Reads the running downloads out of one log of the small LevelDB database "shared_proto_db" of a Chromium profile (BE-78). The log only grows, so each
/// call reads what is new. The format belongs to the browser: whatever is not as expected is left alone.
/// </summary>
internal sealed class ChromiumDownloadLog(string path)
{
    private const int Block = 32 * 1024;
    private const int Header = 7;
    private const long MostBytes = 64 * 1024 * 1024; // the browsers start a new one far earlier
    private const string Unfinished = ".crdownload";

    private readonly List<byte> _pieces = [];
    private long _at;
    private long _seen;
    private bool _unusable;

    public string Path { get; } = path;

    /// <summary>Applies what was added since the last call. False when the log is gone.</summary>
    public bool Read(IDictionary<string, ChromiumDownload> downloads)
    {
        byte[] added;
        try
        {
            using var file = LocalFile.Open(Path);
            var length = file.Length;
            if (length < _seen)
                (_at, _seen, _unusable) = (0, 0, false);
            if (length == _seen || _unusable || length > MostBytes)
                return true;
            _seen = length;
            added = new byte[length - _at];
            file.Position = _at;
            added = added[..file.ReadAtLeast(added, added.Length, throwOnEndOfStream: false)];
        }
        catch (Exception ex) when (LocalFile.IsExpected(ex))
        {
            return false;
        }

        try
        {
            Apply(added, downloads);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            _unusable = true;
        }

        return true;
    }

    // Blocks of 32 KB with pieces of batches.
    private void Apply(byte[] added, IDictionary<string, ChromiumDownload> downloads)
    {
        var at = 0;
        while (at + Header <= added.Length)
        {
            var left = Block - (int)((_at + at) % Block);
            if (left < Header)
            {
                at += left;
                continue;
            }

            int length = BinaryPrimitives.ReadUInt16LittleEndian(added.AsSpan(at + 4));
            var kind = added[at + 6];
            if (kind is 0 or > 4 || at + Header + length > added.Length)
                break; // not written yet
            if (kind is 1 or 2)
                _pieces.Clear();
            _pieces.AddRange(added.AsSpan(at + Header, length));
            at += Header + length;
            if (kind is 1 or 4)
            {
                Batch(_pieces.ToArray(), downloads);
                _pieces.Clear();
            }
        }

        _at += Math.Min(at, added.Length);
    }

    private static void Batch(byte[] batch, IDictionary<string, ChromiumDownload> downloads)
    {
        var at = 12;
        while (at < batch.Length)
        {
            var put = batch[at++] == 1;
            var key = Take(batch, ref at);
            var value = put ? Take(batch, ref at) : default;
            if (!key.StartsWith("21_download,"u8))
                continue;
            var id = Encoding.ASCII.GetString(key);
            if (put && Inner(Inner(value, 1), 4) is { Length: > 0 } progress && Describe(progress) is { } download)
                downloads[id] = download;
            else
                downloads.Remove(id);
        }
    }

    // Null for what is not running any more, and for what the browser fetches for itself.
    private static ChromiumDownload? Describe(ReadOnlySpan<byte> progress)
    {
        long total = 0, state = 0, paused = 0, ofTheBrowser = 0;
        ReadOnlySpan<byte> file = default;
        var at = 0;
        while (Next(progress, ref at, out var number, out var value, out var bytes))
        {
            switch (number)
            {
                case 10: total = value; break;
                case 13: file = bytes; break;
                case 20: ofTheBrowser = value; break;
                case 21: state = value; break;
                case 24: paused = value; break;
            }
        }

        if (state != 0 || ofTheBrowser != 0 || file.Length < 8)
            return null;
        var characters = BinaryPrimitives.ReadInt32LittleEndian(file[4..]);
        if (characters <= 0 || characters > (file.Length - 8) / 2)
            return null;
        var path = Encoding.Unicode.GetString(file.Slice(8, characters * 2));
        return LocalFile.IsOnADrive(path) && path.EndsWith(Unfinished, StringComparison.OrdinalIgnoreCase) ? new(Math.Max(0, total), path, paused != 0) : null;
    }

    private static ReadOnlySpan<byte> Inner(ReadOnlySpan<byte> message, int wanted)
    {
        var at = 0;
        while (Next(message, ref at, out var number, out _, out var bytes))
        {
            if (number == wanted)
                return bytes;
        }

        return default;
    }

    // One field of a protocol buffer.
    private static bool Next(ReadOnlySpan<byte> message, scoped ref int at, out int number, out long value, out ReadOnlySpan<byte> bytes)
    {
        number = 0;
        value = 0;
        bytes = default;
        if (at >= message.Length)
            return false;
        var tag = Number(message, ref at);
        number = (int)(tag >> 3);
        switch (tag & 7)
        {
            case 0: value = (long)Number(message, ref at); return true;
            case 1: at += 8; return true;
            case 2: bytes = Take(message, ref at); return true;
            case 5: at += 4; return true;
            default: return false;
        }
    }

    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> bytes, scoped ref int at)
    {
        var length = checked((int)Number(bytes, ref at));
        var taken = bytes.Slice(at, length);
        at += length;
        return taken;
    }

    private static ulong Number(ReadOnlySpan<byte> bytes, scoped ref int at)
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
