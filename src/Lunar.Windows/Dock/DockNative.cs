using System.Runtime.InteropServices;
using System.Text;

namespace Lunar.Windows.Dock;

/// <summary>The Windows calls behind the dock. Handles and COM objects never leave this layer.</summary>
internal static class DockNative
{
    internal const int GwlExStyle = -20;
    internal const long WsExToolWindow = 0x80;
    internal const long WsExAppWindow = 0x40000;
    internal const long WsExNoActivate = 0x08000000;
    internal const uint GwOwner = 4;
    internal const uint GaRootOwner = 3;
    internal const int DwmaCloaked = 14;
    internal const int SwMinimize = 6;
    internal const int SwRestore = 9;
    internal const uint WmClose = 0x0010;
    internal const int ErrorAccessDenied = 5;
    internal const int BytesPerPixel = 4;

    private const uint ProcessQueryLimited = 0x1000;
    private const ushort VtLpwstr = 31;

    internal static readonly PropertyKey AppUserModelId = new() { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
    internal static readonly PropertyKey LinkTarget = new() { Format = new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), Id = 2 };
    internal static readonly PropertyKey LinkArguments = new() { Format = new Guid("436F2667-14E2-4FEB-B30A-146C53B5B674"), Id = 100 };

    /// <summary>The full path of a process's program, also of one that runs as administrator; null when it is gone or protected.</summary>
    internal static string? PathOf(uint process) => WithProcess(process, handle =>
    {
        var text = new StringBuilder(1024);
        var size = text.Capacity;
        return QueryFullProcessImageName(handle, 0, text, ref size) ? text.ToString() : null;
    });

    /// <summary>The app ID of a packaged app's process; null for any other.</summary>
    internal static string? PackagedAppId(uint process) => WithProcess(process, handle =>
    {
        var text = new StringBuilder(256);
        var size = (uint)text.Capacity;
        return GetApplicationUserModelId(handle, ref size, text) == 0 ? text.ToString() : null;
    });

    /// <summary>The app ID that the window itself carries, or null.</summary>
    internal static string? AppIdOf(nint window)
    {
        var id = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window, ref id, out var properties) != 0)
            return null;
        try
        {
            var key = AppUserModelId;
            if (properties.GetValue(ref key, out var value) != 0)
                return null;
            var text = value.Type == VtLpwstr ? Marshal.PtrToStringUni(value.Pointer) : null;
            _ = PropVariantClear(ref value);
            return string.IsNullOrEmpty(text) ? null : text;
        }
        finally
        {
            Marshal.ReleaseComObject(properties);
        }
    }

    internal static string TitleOf(nint window)
    {
        var length = GetWindowTextLength(window);
        if (length == 0)
            return string.Empty;
        var text = new StringBuilder(length + 1);
        _ = GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    internal static string ClassOf(nint window)
    {
        var name = new StringBuilder(128);
        _ = GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    internal static bool IsCloaked(nint window) => DwmGetWindowAttribute(window, DwmaCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static string? WithProcess(uint process, Func<nint, string?> read)
    {
        var handle = OpenProcess(ProcessQueryLimited, false, process);
        if (handle == 0)
            return null;
        try
        {
            return read(handle);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    internal delegate bool EnumProc(nint window, nint data);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant
    {
        [FieldOffset(0)]
        public ushort Type;

        [FieldOffset(8)]
        public nint Pointer;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PixelSize
    {
        public int Width, Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BitmapInfo
    {
        public int Type, Width, Height, Stride;
        public ushort Planes, BitsPerPixel;
        public nint Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BitmapHeader
    {
        public int Size, Width, Height;
        public ushort Planes, BitsPerPixel;
        public int Compression, ImageSize, XPerMeter, YPerMeter, ColorsUsed, ColorsImportant;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint count);

        [PreserveSig]
        int GetAt(uint index, out PropertyKey key);

        [PreserveSig]
        int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(PixelSize size, int flags, out nint bitmap);
    }

    [ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEnumShellItems
    {
        [PreserveSig]
        int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out IShellItem2? item, out uint fetched);
    }

    // The order of the methods is the interface; those without a use here only keep their place.
    [ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellItem2
    {
        [PreserveSig]
        int BindToHandler(nint context, ref Guid handler, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IEnumShellItems? result);

        void GetParent();

        [PreserveSig]
        int GetDisplayName(uint form, out nint name);

        void GetAttributes();

        void Compare();

        void GetPropertyStore();

        void GetPropertyStoreWithCreateObject();

        void GetPropertyStoreForKeys();

        void GetPropertyDescriptionList();

        void Update();

        void GetProperty();

        void GetClsid();

        void GetFileTime();

        void GetInt32();

        [PreserveSig]
        int GetString(ref PropertyKey key, out nint text);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool EnumWindows(EnumProc each, nint data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsIconic(nint window);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW", CharSet = CharSet.Unicode)]
    internal static extern int GetWindowTextLength(nint window);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, StringBuilder text, int size);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder name, int size);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    internal static extern nint GetWindowLongPtr(nint window, int index);

    [DllImport("user32.dll")]
    internal static extern nint GetWindow(nint window, uint relation);

    [DllImport("user32.dll")]
    internal static extern nint GetAncestor(nint window, uint relation);

    [DllImport("user32.dll")]
    internal static extern nint GetLastActivePopup(nint window);

    [DllImport("user32.dll")]
    internal static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll")]
    internal static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ShowWindowAsync(nint window, int how);

    [DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(nint process, ref uint size, StringBuilder text);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder text, ref int size);

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(nint window, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    internal static extern int SHCreateItemFromParsingName(string name, nint context, ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object? item);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")]
    internal static extern int GetObject(nint handle, int size, out BitmapInfo info);

    [DllImport("gdi32.dll")]
    internal static extern int GetDIBits(nint context, nint bitmap, uint first, uint lines, [Out] byte[] pixels, ref BitmapHeader header, uint usage);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DeleteObject(nint handle);

    [DllImport("gdi32.dll")]
    internal static extern nint CreateCompatibleDC(nint context);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DeleteDC(nint context);
}
