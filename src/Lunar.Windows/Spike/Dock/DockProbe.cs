namespace Lunar.Windows.Spike.Dock;

/// <summary>Sprint 17: what Windows lets a dock do. Temporary, not the product. No window titles, file names or addresses are written.</summary>
internal static class DockProbe
{
    internal static async Task<bool> RunAsync(string[] args)
    {
        switch (args)
        {
            case ["taskbar", "state"]:
                Console.WriteLine(TaskbarProbe.Describe());
                return true;
            case ["taskbar", "hold", var how, var seconds]:
                await TaskbarProbe.HoldAsync(how, double.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture));
                return true;
            case ["taskbar", "guard", var parent]:
                TaskbarProbe.Guard(int.Parse(parent, System.Globalization.CultureInfo.InvariantCulture));
                return true;
            case ["usage", var seconds, var every]:
                UsageProbe.Run(int.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture), int.Parse(every, System.Globalization.CultureInfo.InvariantCulture));
                return true;
            case ["apps"]:
                AppsProbe.List();
                return true;
            case ["forward", var process]:
                AppsProbe.Forward(process);
                return true;
            case ["front"]:
                AppsProbe.Front();
                return true;
            case ["downloads", var userData, var seconds]:
                DownloadProbe.Watch(userData, int.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture), 1000);
                return true;
            default:
                return false;
        }
    }
}
