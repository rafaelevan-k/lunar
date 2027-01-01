using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.Shell;

namespace Lunar.Windows.Shell;

/// <summary><see cref="IWindowFrame"/> with <c>DwmSetWindowAttribute</c>. The colour needs Windows 11; an older build refuses it and keeps its own.</summary>
public sealed class WindowsWindowFrame : IWindowFrame
{
    private const int UseImmersiveDarkMode = 20;
    private const int CaptionColor = 35;
    private const int ColorDefault = -1;

    public void Paint(nint windowHandle, bool dark, int? color)
    {
        if (windowHandle == 0)
            return;
        var mode = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(windowHandle, UseImmersiveDarkMode, ref mode, sizeof(int));
        var caption = color is { } rgb ? ToColorRef(rgb) : ColorDefault;
        _ = DwmSetWindowAttribute(windowHandle, CaptionColor, ref caption, sizeof(int));
    }

    /// <summary>Windows wants 0x00BBGGRR.</summary>
    internal static int ToColorRef(int rgb) => ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
