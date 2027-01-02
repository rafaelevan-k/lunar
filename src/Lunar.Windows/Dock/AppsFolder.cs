using System.Runtime.InteropServices;
using Lunar.Application.Dock;

namespace Lunar.Windows.Dock;

/// <summary>
/// The shell's Applications folder, the list behind the Start menu. It tells which app a program belongs to, so that an open desktop app and its pin are
/// the same place in the dock. Read once and again when an unknown program turns up, at most every <see cref="ReadAgainAfter"/>.
/// </summary>
internal sealed class AppsFolder(TimeProvider? time = null)
{
    internal const string Root = @"shell:AppsFolder\";
    private const string FileExplorer = "Microsoft.Windows.Explorer";
    private const int IconOnly = 4; // SIIGBF_ICONONLY: the app's own picture, never a preview
    private const uint NormalName = 0;
    private static readonly TimeSpan ReadAgainAfter = TimeSpan.FromMinutes(1);
    private static readonly string ExplorerPath = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows), "explorer.exe");

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _found = new(StringComparer.OrdinalIgnoreCase); // under _gate
    private Dictionary<string, string>? _byProgram;
    private DateTimeOffset _readAt;

    /// <summary>The app ID of a desktop program, or its path when it has no entry of its own.</summary>
    internal string KeyOf(string program)
    {
        if (string.Equals(program, ExplorerPath, StringComparison.OrdinalIgnoreCase))
            return FileExplorer;
        lock (_gate)
        {
            if (_byProgram is null || (!_byProgram.ContainsKey(program) && _time.GetUtcNow() - _readAt > ReadAgainAfter))
            {
                _byProgram = Read();
                _readAt = _time.GetUtcNow();
            }

            return _byProgram.GetValueOrDefault(program, program);
        }
    }

    /// <summary><see cref="Has"/>, asked once for an app that is there. One that is not may still be installed.</summary>
    internal bool Knows(string id)
    {
        lock (_gate)
        {
            if (_found.Contains(id))
                return true;
        }

        if (!Has(id))
            return false;
        lock (_gate)
            _found.Add(id);
        return true;
    }

    /// <summary>Whether there is such an app. The taskbar also has buttons that are none, such as This PC.</summary>
    internal static bool Has(string key)
    {
        var id = typeof(DockNative.IShellItem2).GUID;
        if (DockNative.SHCreateItemFromParsingName(Path.IsPathFullyQualified(key) ? key : Root + key, 0, ref id, out var item) != 0 || item is null)
            return false;
        Marshal.ReleaseComObject(item);
        return true;
    }

    /// <summary>The app's name and picture; null when there is no such app.</summary>
    internal static AppFace? Describe(string key, int size)
    {
        var id = typeof(DockNative.IShellItem2).GUID;
        var isPath = Path.IsPathFullyQualified(key);
        if (DockNative.SHCreateItemFromParsingName(isPath ? key : Root + key, 0, ref id, out var item) != 0 || item is null)
            return null;
        try
        {
            var name = isPath ? NameOfProgram(key) : Text(((DockNative.IShellItem2)item).GetDisplayName(NormalName, out var text), text);
            return string.IsNullOrWhiteSpace(name) ? null : new AppFace(name, Picture((DockNative.IShellItemImageFactory)item, size));
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    private static string NameOfProgram(string path)
    {
        try
        {
            var description = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription;
            if (!string.IsNullOrWhiteSpace(description))
                return description.Trim();
        }
        catch (FileNotFoundException)
        {
            return string.Empty;
        }

        return Path.GetFileNameWithoutExtension(path);
    }

    private static AppIcon? Picture(DockNative.IShellItemImageFactory factory, int size)
    {
        if (factory.GetImage(new DockNative.PixelSize { Width = size, Height = size }, IconOnly, out var bitmap) != 0)
            return null;
        var context = DockNative.CreateCompatibleDC(0);
        try
        {
            if (DockNative.GetObject(bitmap, Marshal.SizeOf<DockNative.BitmapInfo>(), out var info) == 0 || info.Width <= 0 || info.Height <= 0)
                return null;
            var header = new DockNative.BitmapHeader
            {
                Size = Marshal.SizeOf<DockNative.BitmapHeader>(),
                Width = info.Width,
                Height = -info.Height, // from the top
                Planes = 1,
                BitsPerPixel = DockNative.BytesPerPixel * 8
            };
            var pixels = new byte[info.Width * info.Height * DockNative.BytesPerPixel];
            if (DockNative.GetDIBits(context, bitmap, 0, (uint)info.Height, pixels, ref header, 0) != info.Height)
                return null;
            Premultiply(pixels);
            return new AppIcon(info.Width, info.Height, pixels);
        }
        finally
        {
            DockNative.DeleteDC(context);
            DockNative.DeleteObject(bitmap);
        }
    }

    /// <summary>
    /// The shell gives most pictures with premultiplied alpha and some without. A colour brighter than its alpha shows the second kind. A picture
    /// without any alpha is a solid one.
    /// </summary>
    internal static void Premultiply(byte[] pixels)
    {
        bool straight = false, seen = false;
        for (var i = 0; i < pixels.Length; i += DockNative.BytesPerPixel)
        {
            var alpha = pixels[i + 3];
            seen |= alpha != 0;
            straight |= pixels[i] > alpha || pixels[i + 1] > alpha || pixels[i + 2] > alpha;
        }

        for (var i = 0; i < pixels.Length; i += DockNative.BytesPerPixel)
        {
            if (!seen)
                pixels[i + 3] = 255;
            else if (straight)
                for (var c = 0; c < 3; c++)
                    pixels[i + c] = (byte)(pixels[i + c] * pixels[i + 3] / 255);
        }
    }

    private static Dictionary<string, string> Read()
    {
        Dictionary<string, string> byProgram = new(StringComparer.OrdinalIgnoreCase);
        var id = typeof(DockNative.IShellItem2).GUID;
        if (DockNative.SHCreateItemFromParsingName(Root.TrimEnd('\\'), 0, ref id, out var folder) != 0 || folder is null)
            return byProgram;
        HashSet<string> plain = new(StringComparer.OrdinalIgnoreCase);
        var handler = new Guid("94F60519-2850-4924-AA5A-D15E84868039"); // BHID_EnumItems
        var list = typeof(DockNative.IEnumShellItems).GUID;
        if (((DockNative.IShellItem2)folder).BindToHandler(0, ref handler, ref list, out var items) == 0 && items is not null)
        {
            while (items.Next(1, out var item, out var fetched) == 0 && fetched == 1 && item is not null)
            {
                var target = Text(item, DockNative.LinkTarget);
                var app = Text(item, DockNative.AppUserModelId);
                if (target is not null && app is not null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    // One program can have several entries, such as a tool and its help. The one without arguments is the app itself.
                    var isPlain = Text(item, DockNative.LinkArguments) is null;
                    if (isPlain && plain.Add(target))
                        byProgram[target] = app;
                    else
                        byProgram.TryAdd(target, app);
                }

                Marshal.ReleaseComObject(item);
            }

            Marshal.ReleaseComObject(items);
        }

        Marshal.ReleaseComObject(folder);
        return byProgram;
    }

    private static string? Text(DockNative.IShellItem2 item, DockNative.PropertyKey key) => Text(item.GetString(ref key, out var text), text);

    private static string? Text(int result, nint text)
    {
        if (result != 0 || text == 0)
            return null;
        try
        {
            return Marshal.PtrToStringUni(text) is { Length: > 0 } value ? value : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }
}
