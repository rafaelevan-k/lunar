using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Lunar.Windows.Spike.Dock;

/// <summary>BE-71: the windows that belong in a dock, whose they are, their icons, and opening Start. Titles are counted, never written.</summary>
internal static class AppsProbe
{
    internal static void List()
    {
        var clock = Stopwatch.StartNew();
        var found = Windows();
        var scan = clock.Elapsed.TotalMilliseconds;
        var apps = found.GroupBy(w => w.Key, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var app in apps)
        {
            clock.Restart();
            var size = IconSize(app.First());
            Console.WriteLine($"{(app.First().AppId is null ? "program" : "app id ")} windows={app.Count()} minimized={app.Count(w => IsIconic(w.Window))} icon={size} in {clock.Elapsed.TotalMilliseconds:0.0} ms  {Short(app.Key)}");
        }

        Console.WriteLine($"{found.Count} windows, {apps.Count} apps, {scan:0.0} ms");
    }

    /// <summary>Opens a window of this program's own, sends it behind, brings it forward and minimizes it.</summary>
    internal static void Forward(string process)
    {
        var before = GetForegroundWindow();
        var window = Windows().FirstOrDefault(w => w.Key.Contains(process, StringComparison.OrdinalIgnoreCase));
        if (window is null)
        {
            Console.WriteLine("no such window");
            return;
        }

        if (IsIconic(window.Window))
            ShowWindow(window.Window, 9);
        var asked = SetForegroundWindow(window.Window);
        Thread.Sleep(400);
        Console.WriteLine($"asked={asked} in front={GetForegroundWindow() == window.Window}");
        ShowWindow(window.Window, 6);
        Thread.Sleep(400);
        Console.WriteLine($"minimized={IsIconic(window.Window)}");
        SetForegroundWindow(before);
    }

    /// <summary>Who is in front, by class only: shows whether Start, the quick settings or the tray opened.</summary>
    internal static void Front()
    {
        var window = GetForegroundWindow();
        var name = new StringBuilder(128);
        _ = GetClassName(window, name, 128);
        _ = GetWindowThreadProcessId(window, out var id);
        GetWindowRect(window, out var area);
        _ = DwmGetWindowAttribute(window, 14, out var cloaked, 4);
        Console.WriteLine($"front: {name} of {Short(PathOf(id) ?? "?")} visible={IsWindowVisible(window)} cloaked={cloaked} {area.Left},{area.Top},{area.Right},{area.Bottom}");
    }

    private sealed record Found(nint Window, string Key, string? AppId, string? Path);

    private static List<Found> Windows()
    {
        List<Found> found = [];
        EnumWindows((window, data) =>
        {
            if (!BelongsInADock(window))
                return true;
            _ = GetWindowThreadProcessId(window, out var id);
            var path = PathOf(id);
            var appId = AppIdOf(window) ?? PackagedAppId(id);
            if (path is not null && path.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) && appId is null)
                return true;
            found.Add(new(window, appId ?? path ?? "?", appId, path));
            return true;
        }, 0);
        return found;
    }

    // The rule of the taskbar: visible, not hidden by Windows (another desktop, a suspended Store app), and no tool window or owned window unless it asks for a button.
    private static bool BelongsInADock(nint window)
    {
        if (!IsWindowVisible(window) || GetWindowTextLength(window) == 0)
            return false;
        var style = (long)GetWindowLongPtr(window, -20);
        var asks = (style & 0x40000) != 0;
        if (!asks && ((style & 0x80) != 0 || (style & 0x08000000) != 0 || GetWindow(window, 4) != 0))
            return false;
        return DwmGetWindowAttribute(window, 14, out var cloaked, 4) != 0 || cloaked == 0;
    }

    private static string? PathOf(uint id)
    {
        var process = OpenProcess(0x1000, false, id);
        if (process == 0)
            return null;
        try
        {
            var text = new StringBuilder(1024);
            var size = text.Capacity;
            return QueryFullProcessImageName(process, 0, text, ref size) ? text.ToString() : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    // A Store or packaged app says who it is by its process, when its window does not.
    private static string? PackagedAppId(uint id)
    {
        var process = OpenProcess(0x1000, false, id);
        if (process == 0)
            return null;
        try
        {
            var text = new StringBuilder(256);
            var size = (uint)text.Capacity;
            return GetApplicationUserModelId(process, ref size, text) == 0 ? text.ToString() : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static string? AppIdOf(nint window)
    {
        var store = new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
        if (SHGetPropertyStoreForWindow(window, ref store, out var properties) != 0)
            return null;
        var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
        try
        {
            if (properties.GetValue(ref key, out var value) != 0)
                return null;
            var text = value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null;
            _ = PropVariantClear(ref value);
            return string.IsNullOrEmpty(text) ? null : text;
        }
        finally
        {
            Marshal.ReleaseComObject(properties);
        }
    }

    private static string IconSize(Found window)
    {
        var factory = new Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B");
        foreach (var name in new[] { window.AppId is null ? null : @"shell:AppsFolder\" + window.AppId, window.Path })
        {
            if (name is null || SHCreateItemFromParsingName(name, 0, ref factory, out var item) != 0)
                continue;
            try
            {
                if (item.GetImage(new Size { Width = 96, Height = 96 }, 4, out var bitmap) != 0)
                    continue;
                _ = GetObject(bitmap, Marshal.SizeOf<Bitmap>(), out var info);
                DeleteObject(bitmap);
                return $"{info.Width}x{info.Height}x{info.Bits} from {(name.StartsWith("shell:", StringComparison.Ordinal) ? "app id" : "file")}";
            }
            finally
            {
                Marshal.ReleaseComObject(item);
            }
        }

        return "none";
    }

    private static string Short(string key) => key.Contains('\\', StringComparison.Ordinal) ? Path.GetFileName(key) : key.Length > 40 ? key[..40] : key;

    private delegate bool EnumProc(nint window, nint data);

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);

        [PreserveSig] int GetAt(uint index, out PropertyKey key);

        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Size size, int flags, out nint bitmap);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Pointer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size
    {
        public int Width, Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int Type, Width, Height, Stride;
        public ushort Planes, Bits;
        public nint Data;
    }

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc each, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out TaskbarProbe.Rect area);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(nint window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int how);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetApplicationUserModelId(nint process, ref uint size, StringBuilder text);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")] private static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder text, ref int size);
    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(nint window, ref Guid id, out IPropertyStore store);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string name, nint context, ref Guid id, out IShellItemImageFactory item);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);
    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(nint handle, int size, out Bitmap info);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
}
