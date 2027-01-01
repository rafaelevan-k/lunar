using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell;
using Lunar.Desktop.Navigation;
using Lunar.Desktop.Shell;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Shell;

// FE-55 (ADR-0042): files dropped on the closed island land in the Converter.
public sealed class PillDropTests
{
    private static readonly string[] Files = [@"C:\Lunar test\a.png", @"C:\Lunar test\b.png"];

    private static string Word => Lunar.Desktop.Resources.Strings.Get("Island.DropToConvert");

    private static DragEventArgs Send(Rig rig, RoutedEvent what, object? data = null)
    {
        var package = data as IDataObject ?? new DataObject(DataFormats.FileDrop, Files);
        var args = (DragEventArgs)typeof(DragEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
            .Invoke([package, DragDropKeyStates.LeftMouseButton, DragDropEffects.All, rig.PillBorder, new Point(5, 5)]);
        args.RoutedEvent = what;
        rig.PillBorder.RaiseEvent(args);
        return args;
    }

    private static string? Said(Rig rig)
    {
        rig.Settle(); // content is in the tree after the next layout
        return rig.Shell.Children.OfType<ContentControl>().Select(c => c.Content).OfType<NoticePillView>().FirstOrDefault(v => v.IsVisible)?.Message?.Words;
    }

    [Theory]
    [InlineData(IslandStyle.Pill)]
    [InlineData(IslandStyle.Notch)]
    public void TheIslandSaysSoAndOpensTheConverterWithTheFiles(IslandStyle style) => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.UseStyle(style);
        var timer = new Features.MediaPillTests.FakeTimer();
        using var drop = new PillDrop(rig.PillBorder, rig.Island, rig.Activity, rig.Navigation, rig.Converter, timer);
        var width = rig.Island.IdleWidth;

        var over = Send(rig, DragDrop.DragEnterEvent);
        Assert.Equal(DragDropEffects.Copy, over.Effects);
        Assert.Equal(Word, Said(rig));
        Assert.True(rig.Island.IdleWidth > width);
        rig.Rest();

        // It leaves one element and enters the next: no flicker. Then it really leaves.
        Send(rig, DragDrop.DragLeaveEvent);
        Assert.Equal(Word, Said(rig));
        Send(rig, DragDrop.DragOverEvent);
        Assert.False(timer.Pending.HasValue);
        Send(rig, DragDrop.DragLeaveEvent);
        timer.Fire();
        Assert.Null(Said(rig));
        Assert.Equal(width, rig.Island.IdleWidth);
        Assert.Empty(rig.Converter.Items);

        rig.Converter.ShowConversionsCommand.Execute(null); // earlier conversions are on screen: the list comes back
        Send(rig, DragDrop.DragOverEvent);
        Assert.Equal(DragDropEffects.Copy, Send(rig, DragDrop.DropEvent).Effects);
        Assert.Null(Said(rig));
        Assert.Equal(2, rig.Converter.Items.Count);
        Assert.True(rig.Converter.IsFilesStep);
        Assert.Equal(IslandPage.Converter, rig.Navigation.SelectedPage);
        Pump(() => rig.Island.State == IslandVisualState.Expanded);
        Assert.Null(rig.Shell.ShownCard);
        Assert.False(rig.Converter.Queue.HasRows); // nothing converts by itself
    });

    [Fact]
    public void RefusedForTextWhileOpenOrWithoutTheConverter() => RunOnSta(() =>
    {
        using var rig = new Rig();
        using (new PillDrop(rig.PillBorder, rig.Island, rig.Activity, rig.Navigation, rig.Converter, new Features.MediaPillTests.FakeTimer()))
        {
            Refused(new DataObject(DataFormats.UnicodeText, "words"));

            rig.Navigation.Arrange(PageLayout.Parse(null, "Converter"));
            Refused();
            rig.Navigation.Arrange(PageLayout.Parse(null, null));

            // Hovering, and the page is hidden or its dialog opens before the drop.
            Assert.Equal(DragDropEffects.Copy, Send(rig, DragDrop.DragOverEvent).Effects);
            typeof(Lunar.Desktop.Features.Converter.ConverterPageViewModel).GetProperty("IsDialogOpen")!.SetValue(rig.Converter, true);
            Refused();
            typeof(Lunar.Desktop.Features.Converter.ConverterPageViewModel).GetProperty("IsDialogOpen")!.SetValue(rig.Converter, false);

            rig.Open(true);
            Refused();
        }

        Assert.False(rig.PillBorder.AllowDrop);

        void Refused(object? data = null)
        {
            Assert.Equal(DragDropEffects.None, Send(rig, DragDrop.DragOverEvent, data).Effects);
            Assert.Null(Said(rig));
            Assert.Equal(DragDropEffects.None, Send(rig, DragDrop.DropEvent, data).Effects);
            Assert.Empty(rig.Converter.Items);
        }
    });

    [Fact]
    public void WhatRunsGoesOn() => RunOnSta(() =>
    {
        using var rig = new Rig();
        using var drop = new PillDrop(rig.PillBorder, rig.Island, rig.Activity, rig.Navigation, rig.Converter, new Features.MediaPillTests.FakeTimer());
        rig.Record(true);
        Send(rig, DragDrop.DragOverEvent);
        Assert.Equal(Word, Said(rig));
        Assert.Equal(IslandActivity.Recording, rig.Activity.Current); // the line and the circle stay with it

        Send(rig, DragDrop.DropEvent);
        Pump(() => rig.Island.State == IslandVisualState.Expanded);
        Assert.True(rig.Records.ShowsInIsland);
        rig.Open(false);
        Assert.True(rig.RecordingView.IsVisible);
    });

    [Fact]
    public void RendersTheDrop()
    {
        var dir = Environment.GetEnvironmentVariable("LUNAR_RENDER_DIR");
        if (string.IsNullOrEmpty(dir))
            Assert.Skip("Renders PNGs for a person to look at; set LUNAR_RENDER_DIR to a folder to run it.");
        RunOnSta(() =>
        {
            foreach (var style in new[] { IslandStyle.Pill, IslandStyle.Notch })
                foreach (var language in new[] { "en", "id" })
                {
                    using var rig = new Rig();
                    rig.UseStyle(style);
                    var view = new NoticePillView();
                    view.Show(new PillMessage("\uE8AB", Lunar.Desktop.Resources.Strings.All(language)["Island.DropToConvert"]));
                    rig.Activity.SetBanner(IslandBanner.Drop, view);
                    rig.Rest();
                    SecondActivityTests.SavePicture(rig, dir, $"drop-{style}-{language}");
                }
        });
    }

    // ---- the real thing, on request only --------------------------------------------------------------------------

    [Fact]
    public void ARealFileDraggedFromAnotherAppIsTaken()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LUNAR_REAL_POINTER")))
            Assert.Skip("Moves the real pointer. Set LUNAR_REAL_POINTER=1 to run it.");
        RunOnSta(DragARealFile);
    }

    private static void DragARealFile()
    {
        SetThreadDpiAwarenessContext(-4);
        var file = Path.Combine(Path.GetTempPath(), "lunar-drop-" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(file, [0x89, 0x50, 0x4E, 0x47]);
        const string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.Text = 'Lunar drop test'; $f.TopMost = $true; "
            + "$f.StartPosition = 'Manual'; $f.SetBounds(200, 520, 260, 180); $f.Add_MouseDown({ [void]$f.DoDragDrop((New-Object Windows.Forms.DataObject('FileDrop', "
            + "[string[]]@($env:LUNAR_DROP_FILE))), 'Copy') }); [void]$f.ShowDialog()";
        var start = new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-STA", "-WindowStyle", "Hidden", "-Command", script }, UseShellExecute = false, CreateNoWindow = true };
        start.Environment["LUNAR_DROP_FILE"] = file;
        using var app = Process.Start(start)!;
        GetCursorPos(out var before);
        try
        {
            nint other = 0;
            Pump(() => (other = FindWindow(null, "Lunar drop test")) != 0 && IsWindowVisible(other));
            GetWindowRect(other, out var from);

            using var rig = new Rig();
            using var drop = new PillDrop(rig.PillBorder, rig.Island, rig.Activity, rig.Navigation, rig.Converter, new DispatcherOneShotTimer());
            var changes = 0;
            rig.Island.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(IslandViewModel.IdleWidth) ? 1 : 0;
            var pill = rig.Window.Outline()!;

            SetCursorPos((from.Left + from.Right) / 2, (from.Top + from.Bottom) / 2);
            PumpFor(80);
            mouse_event(0x02, 0, 0, 0, 0);
            PumpFor(150);
            for (var step = 1; step <= 10; step++)
            {
                SetCursorPos(pill.X + 12 + step, pill.Y + pill.Height / 2); // near the edge, where the pill grows under the pointer
                PumpFor(40);
            }

            PumpFor(500);
            Assert.Equal(Word, Said(rig));
            Assert.Equal(1, changes); // no flicker while it grows
            mouse_event(0x04, 0, 0, 0, 0);
            Pump(() => rig.Island.State == IslandVisualState.Expanded);
            Assert.Equal(file, Assert.Single(rig.Converter.Items).FullPath);
            Assert.Equal(IslandPage.Converter, rig.Navigation.SelectedPage);
        }
        finally
        {
            mouse_event(0x04, 0, 0, 0, 0);
            SetCursorPos(before.X, before.Y);
            app.Kill();
            app.WaitForExit();
            File.Delete(file);
        }
    }

    private static void PumpFor(int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        Pump(() => clock.ElapsedMilliseconds >= milliseconds);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, int x, int y, int data, nint extra);

    [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string? className, string windowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out NativeRect rect);
}
