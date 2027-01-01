using System.Runtime.InteropServices;
using Lunar.Windows.Shell;

namespace Lunar.Windows.Dock;

/// <summary>The names of the apps on the Windows taskbar, read through UI Automation as a screen reader does (BE-71). Used once, for the first pins.</summary>
internal static class TaskbarButtons
{
    private const string Prefix = "Appid: ";
    private const int Descendants = 4;
    private const int AutomationId = 30011;

    internal static IReadOnlyList<string> Read()
    {
        List<string> apps = [];
        var bar = TaskbarNative.FindWindowEx(0, 0, "Shell_TrayWnd", null);
        if (bar == 0 || Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E"))!) is not IUIAutomation automation)
            return apps;
        try
        {
            if (automation.ElementFromHandle(bar, out var root) != 0 || root is null
                || automation.CreateTrueCondition(out var any) != 0
                || root.FindAll(Descendants, any, out var all) != 0 || all is null)
            {
                return apps;
            }

            _ = all.GetLength(out var count);
            for (var i = 0; i < count; i++)
            {
                if (all.GetElement(i, out var element) == 0 && element is not null
                    && element.GetCurrentPropertyValue(AutomationId, out var value) == 0
                    && value is string id && id.StartsWith(Prefix, StringComparison.Ordinal))
                {
                    apps.Add(id[Prefix.Length..]);
                }
            }

            return apps;
        }
        finally
        {
            Marshal.ReleaseComObject(automation);
        }
    }

    // The order of the methods is the interface; those without a use here only keep their place.
    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void CompareElements();

        void CompareRuntimeIds();

        void GetRootElement();

        [PreserveSig]
        int ElementFromHandle(nint window, out IUIAutomationElement? element);

        void ElementFromPoint();

        void GetFocusedElement();

        void GetRootElementBuildCache();

        void ElementFromHandleBuildCache();

        void ElementFromPointBuildCache();

        void GetFocusedElementBuildCache();

        void CreateTreeWalker();

        void GetControlViewWalker();

        void GetContentViewWalker();

        void GetRawViewWalker();

        void GetRawViewCondition();

        void GetControlViewCondition();

        void GetContentViewCondition();

        void CreateCacheRequest();

        [PreserveSig]
        int CreateTrueCondition([MarshalAs(UnmanagedType.IUnknown)] out object condition);
    }

    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus();

        void GetRuntimeId();

        void FindFirst();

        [PreserveSig]
        int FindAll(int scope, [MarshalAs(UnmanagedType.IUnknown)] object condition, out IUIAutomationElementArray? found);

        void FindFirstBuildCache();

        void FindAllBuildCache();

        void BuildUpdatedCache();

        [PreserveSig]
        int GetCurrentPropertyValue(int property, [MarshalAs(UnmanagedType.Struct)] out object? value);
    }

    [ComImport, Guid("14314595-B4BC-4055-95F2-58F2E42C9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElementArray
    {
        [PreserveSig]
        int GetLength(out int length);

        [PreserveSig]
        int GetElement(int index, out IUIAutomationElement? element);
    }
}
