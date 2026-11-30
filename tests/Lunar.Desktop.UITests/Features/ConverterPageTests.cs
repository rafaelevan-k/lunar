using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Lunar.Application.Abstractions.Conversion;
using Lunar.Conversion.Planning;
using Lunar.Desktop.Features.Converter;
using Lunar.Desktop.UITests.Themes;
using Lunar.Domain.Conversion;
using SkiaSharp;
using Xunit;

namespace Lunar.Desktop.UITests.Features;

// FE-20: the real Converter page, real theme and control styles, on an STA thread, bound to the real view model over real synthetic
// files. A physical drag from Explorer and the real Windows file dialog are manual checks (NOT_RUN here).
public sealed class ConverterPageTests
{
    private const double PageWidth = 380;
    private const double PageHeight = 250;

    private sealed class NoPicker : IFilePicker
    {
        public IReadOnlyList<string>? PickFiles() => null;
    }

    private sealed class NoFolders : IFolderPicker
    {
        public string? PickFolder() => null;
    }

    private static ResourceDictionary Load(params string[] relative)
    {
        var path = System.IO.Path.Combine([ThemeTokenTests.DesktopDirectory, .. relative]);
        var text = File.ReadAllText(path).Replace("\"clr-namespace:Lunar.Desktop.Controls\"", "\"clr-namespace:Lunar.Desktop.Controls;assembly=Lunar.Desktop\"")
            .Replace("\"clr-namespace:Lunar.Desktop.Shell\"", "\"clr-namespace:Lunar.Desktop.Shell;assembly=Lunar.Desktop\"");
        return (ResourceDictionary)XamlReader.Parse(text);
    }

    private static void Pump(Task task)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        while (!task.IsCompleted && DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
            Thread.Sleep(2);
        }

        Assert.True(task.IsCompleted, "The check did not finish in time.");
        task.GetAwaiter().GetResult();
        // The check posts its answer to the dispatcher just before its task completes. When the task completed during the sleep above,
        // that answer is still queued, and the page would still say it is checking (Convert disabled, so pressing it does nothing; the
        // CI flake "Rows: []"). One more pass at Background priority runs everything queued at a higher priority, the answer included.
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                StaDispatcher.ShutDownCurrent();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new InvalidOperationException("WPF converter page check failed.", failure);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                yield return match;
            foreach (var nested in Descendants<T>(child))
                yield return nested;
        }
    }

    private static string MakePng(string folder, string name)
    {
        var path = System.IO.Path.Combine(folder, name);
        using var bitmap = new SKBitmap(8, 8);
        bitmap.Erase(new SKColor(10, 120, 200));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private sealed class NullLog : Lunar.Application.Abstractions.Diagnostics.IDiagnosticLog
    {
        public void Write(Lunar.Application.Abstractions.Diagnostics.DiagnosticEvent diagnosticEvent)
        {
        }
    }

    private static void WithPage(string colors, Action<ConverterPage, ConverterPageViewModel, Window, string> check) =>
        WithRigPage(colors, (page, rig, window, folder) => check(page, rig.Page, window, folder));

    private static void WithRigPage(string colors, Action<ConverterPage, ConverterRig, Window, string> check)
    {
        RunOnSta(() =>
        {
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lunar-fe20ui-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var dispatcher = Dispatcher.CurrentDispatcher;
            // The application's dispatcher loop sets this; the pumping used here does not, and without it an awaited command would resume on the pool.
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var rig = ConverterRig.Create(folder + "-rig", new NoPicker(), new NoFolders(), new NullLog(), new StubRenderer(false),
                work => { if (dispatcher.CheckAccess()) work(); else dispatcher.BeginInvoke(work); });
            var page = new ConverterPage { DataContext = rig.Page };
            var window = new Window { Width = PageWidth, Height = PageHeight, Content = page, WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false };
            window.Resources.MergedDictionaries.Add(Load("Themes", colors));
            window.Resources.MergedDictionaries.Add(Load("Themes", "Typography.xaml"));
            window.Resources.MergedDictionaries.Add(Load("Themes", "Spacing.xaml"));
            window.Resources.MergedDictionaries.Add(Load("Themes", "Components.xaml"));
            window.Resources.MergedDictionaries.Add(Load("Controls", "ControlStyles.xaml"));
            window.Show();
            window.UpdateLayout();
            try
            {
                check(page, rig, window, folder);
            }
            finally
            {
                window.Close();
                rig.Dispose();
                foreach (var dir in new[] { folder, folder + "-rig" })
                {
                    try
                    {
                        Directory.Delete(dir, recursive: true);
                    }
                    catch (IOException)
                    {
                    }
                }
            }
        });
    }
    private static void Settle(Window window)
    {
        window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
        window.UpdateLayout();
    }

    [Theory]
    [InlineData("Colors.Dark.xaml")]
    [InlineData("Colors.Light.xaml")]
    [InlineData("Colors.HighContrast.xaml")]
    public void TheEmptyPageInvitesADropAndFitsTheIsland(string colors) => WithPage(colors, (page, model, window, _) =>
    {
        Assert.True(page.AllowDrop);
        var empty = (FrameworkElement)page.FindName("EmptyFace");
        var list = (FrameworkElement)page.FindName("ListScroll");
        Assert.Equal(Visibility.Visible, empty.Visibility);
        Assert.Equal(Visibility.Collapsed, list.Visibility);
        Assert.Equal(5, Descendants<Button>(page).Count(b => b.Command is not null && b.DataContext is TargetOption));
        Assert.True(page.ActualWidth <= PageWidth + 0.5 && page.ActualHeight <= PageHeight + 0.5, "the page stays inside the island");
        Assert.Equal("File converter", AutomationProperties.GetName(page));
    });

    [Fact]
    public void AListShowsEachFileItsReasonAndOnlyTheFormatsThatFit() => WithPage("Colors.Dark.xaml", (page, model, window, folder) =>
    {
        var junk = System.IO.Path.Combine(folder, "notes.txt");
        File.WriteAllText(junk, "hello");
        model.AddFiles([MakePng(folder, "photo.png"), junk]);
        Pump(model.WhenCheckedAsync());
        Settle(window);

        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)page.FindName("EmptyFace")).Visibility);
        var list = (ItemsControl)page.FindName("FileList");
        Assert.Equal(2, list.Items.Count);
        var texts = Descendants<TextBlock>(list).Select(t => t.Text).ToList();
        Assert.Contains("photo.png", texts);
        Assert.Contains(texts, t => t.Contains("isn't supported", StringComparison.Ordinal));
        Assert.Contains(texts, t => t.Contains("PNG picture - Ready.", StringComparison.Ordinal));
        Assert.Equal("1 file ready, 1 can't be converted", ((TextBlock)page.FindName("SummaryText")).Text);

        var names = list.Items.Cast<ConverterItem>().Select(i => i.AutomationName).ToList();
        Assert.All(names, n => Assert.False(string.IsNullOrWhiteSpace(n)));
    });

    [Fact]
    public void AnUnavailableFormatIsDisabledAndAnAvailableOneIsPressable() => WithPage("Colors.Dark.xaml", (page, model, window, folder) =>
    {
        var pdf = System.IO.Path.Combine(folder, "a.pdf");
        using (var stream = new FileStream(pdf, FileMode.Create))
        using (var document = SKDocument.CreatePdf(stream))
        {
            document.BeginPage(100, 100);
            document.EndPage();
            document.Close();
        }

        model.AddFiles([pdf]);
        Pump(model.WhenCheckedAsync());
        Settle(window);

        var buttons = Descendants<Button>((FrameworkElement)page.FindName("FormatList")).ToList();
        Assert.Equal(5, buttons.Count);
        var word = buttons.Single(b => b.Content as string == "DOCX");
        var png = buttons.Single(b => b.Content as string == "PNG");
        Assert.False(word.IsEnabled);
        Assert.True(png.IsEnabled);
        Assert.Contains("not available", AutomationProperties.GetName(word), StringComparison.Ordinal);
        Assert.Contains("selected", AutomationProperties.GetName(png), StringComparison.Ordinal);
    });

    private static string MakePdfFile(string folder, string name)
    {
        var path = System.IO.Path.Combine(folder, name);
        using var stream = new FileStream(path, FileMode.Create);
        using var document = SKDocument.CreatePdf(stream);
        document.BeginPage(100, 100);
        document.EndPage();
        document.Close();
        return path;
    }

    private static void Choose(ConverterPageViewModel model, FileFormat format)
    {
        model.Targets.Single(t => t.Format == format).SelectCommand.Execute(null);
        Pump(model.WhenCheckedAsync());
    }

    private static Visibility Shown(ConverterPage page, string name) => ((FrameworkElement)page.FindName(name)).Visibility;

    [Theory]
    [InlineData("Colors.Dark.xaml")]
    [InlineData("Colors.Light.xaml")]
    [InlineData("Colors.HighContrast.xaml")]
    public void OnlyTheChoicesThatFitTheRouteAreOnScreen(string colors) => WithPage(colors, (page, model, window, folder) =>
    {
        model.AddFiles([MakePng(folder, "a.png")]);
        Pump(model.WhenCheckedAsync());
        Choose(model, FileFormat.Jpg);
        Settle(window);
        Assert.Equal(Visibility.Visible, Shown(page, "QualityBlock"));
        Assert.Equal(Visibility.Visible, Shown(page, "BackgroundBlock"));
        Assert.Equal(Visibility.Collapsed, Shown(page, "PdfBlock"));
        Assert.Equal(Visibility.Collapsed, Shown(page, "LayoutBlock"));
        Assert.Equal(Visibility.Visible, Shown(page, "NoticeList"));
        Assert.Equal("JPEG quality: 90", ((TextBlock)page.FindName("QualityLabel")).Text);

        Choose(model, FileFormat.Pdf);
        Settle(window);
        Assert.Equal(Visibility.Collapsed, Shown(page, "QualityBlock"));
        Assert.Equal(Visibility.Visible, Shown(page, "LayoutBlock"));
    });

    [Fact]
    public void PdfChoicesPasswordAndPageProblemsWorkOnTheRealPage() => WithPage("Colors.Dark.xaml", (page, model, window, folder) =>
    {
        model.AddFiles([MakePdfFile(folder, "a.pdf")]);
        Pump(model.WhenCheckedAsync());
        Settle(window);
        Assert.Equal(Visibility.Visible, Shown(page, "PdfBlock"));
        Assert.Equal(Visibility.Collapsed, Shown(page, "PagesProblemText"));

        ((TextBox)page.FindName("PagesBox")).Text = "x-y";
        Settle(window);
        Assert.Equal(Visibility.Visible, Shown(page, "PagesProblemText"));
        Assert.False(model.CanStart);
        Assert.Contains("pages", model.StartHint, StringComparison.Ordinal);

        ((TextBox)page.FindName("PagesBox")).Text = "1";
        ((PasswordBox)page.FindName("PdfPasswordBox")).Password = "pw-123";
        Settle(window);
        Assert.Equal(Visibility.Collapsed, Shown(page, "PagesProblemText"));
        Assert.True(model.Options.HasPassword);
        Assert.Equal("pw-123", model.CurrentChoices.PdfPassword);
        Assert.True(model.CanStart);
    });

    [Fact]
    public void ReplacingShowsItsWarningAndTheFolderIsShown() => WithPage("Colors.Dark.xaml", (page, model, window, folder) =>
    {
        model.AddFiles([MakePng(folder, "a.png")]);
        Pump(model.WhenCheckedAsync());
        Settle(window);
        Assert.Equal(Visibility.Collapsed, Shown(page, "OverwriteWarning"));
        Assert.Equal(folder, ((TextBlock)page.FindName("FolderText")).Text);

        model.Options.Collisions.Select(Lunar.Application.Conversion.Models.CollisionPolicy.Overwrite);
        Pump(model.WhenCheckedAsync());
        Settle(window);
        Assert.Equal(Visibility.Visible, Shown(page, "OverwriteWarning"));
        Assert.True(((Button)page.FindName("FolderButton")).IsEnabled);
    });

    private static void PumpUntil(Func<bool> condition, Func<string>? describe = null)
    {
        var end = DateTime.UtcNow.AddSeconds(30);
        while (!condition() && DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
            Thread.Sleep(5);
        }

        Assert.True(condition(), "The condition was not met in time." + (describe is null ? string.Empty : " " + describe()));
    }

    /// <summary>What the queue shows, for a failure message: the intermittent Sprint 7 time-out is still undiagnosed (BE-43).</summary>
    private static string Rows(ConverterRig rig) =>
        "Rows: [" + string.Join("; ", rig.Queue.Rows.Select(r => r.State + " / " + r.AutomationName)) + "]";

    [Theory]
    [InlineData("Colors.Dark.xaml")]
    [InlineData("Colors.HighContrast.xaml")]
    public void AStartedConversionAppearsWithItsStateAndButtons(string colors) => WithRigPage(colors, (page, rig, window, folder) =>
    {
        Assert.Equal(Visibility.Collapsed, Shown(page, "QueuePanel"));
        var convert = (Button)page.FindName("ConvertButton");
        Assert.False(convert.IsEnabled);
        Assert.Contains("Add at least one file", ((TextBlock)page.FindName("StartHintText")).Text, StringComparison.Ordinal);

        rig.Page.AddFiles([MakePng(folder, "a.png")]);
        Pump(rig.Page.WhenCheckedAsync());
        rig.Page.Options.SetChosenFolder(folder);
        Pump(rig.Page.WhenCheckedAsync());
        Settle(window);
        Assert.True(convert.IsEnabled);
        Assert.Equal(string.Empty, ((TextBlock)page.FindName("StartHintText")).Text);

        convert.Command.Execute(null);
        PumpUntil(() => rig.Queue.Rows.Count == 1 && rig.Queue.Rows[0].IsFinal);
        Settle(window);

        Assert.Equal(Visibility.Visible, Shown(page, "QueuePanel"));
        var list = (ItemsControl)page.FindName("JobList");
        Assert.Single(list.Items);
        var texts = Descendants<TextBlock>(list).Select(t => t.Text).ToList();
        Assert.Contains("Done", texts);
        Assert.Contains("Saved as a.jpg", texts);
        var buttons = Descendants<Button>(list).Where(b => b.Visibility == Visibility.Visible).Select(b => b.Content as string).ToList();
        Assert.Contains("Show in folder", buttons);
        Assert.DoesNotContain("Cancel", buttons);
        Assert.Equal("1 done", ((TextBlock)page.FindName("QueueSummary")).Text);
        Assert.True(page.IsEnabled && rig.Page.IsEmpty);
    });

    [Fact]
    public void AFailedConversionShowsItsReasonInTheErrorStyleWithTryAgain() => WithRigPage("Colors.Dark.xaml", (page, rig, window, folder) =>
    {
        var broken = System.IO.Path.Combine(folder, "broken.pdf");
        File.WriteAllText(broken, "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\ntrailer\n<< /Root 1 0 R >>\nstartxref\n0\n%%EOF\n");
        rig.Page.AddFiles([broken]);
        Pump(rig.Page.WhenCheckedAsync());
        rig.Page.Options.SetChosenFolder(folder);
        Pump(rig.Page.WhenCheckedAsync());

        var convert = ((Button)page.FindName("ConvertButton")).Command;
        Assert.False(rig.Page.IsChecking);
        Assert.True(convert.CanExecute(null), "Convert is not available: " + rig.Page.StartHint);
        convert.Execute(null);
        PumpUntil(() => rig.Queue.Rows.Count == 1 && rig.Queue.Rows[0].IsFinal, () => Rows(rig));
        Settle(window);

        var list = (ItemsControl)page.FindName("JobList");
        var failed = Descendants<TextBlock>(list).Where(t => t.Visibility == Visibility.Visible && t.Text.EndsWith("Nothing was saved.", StringComparison.Ordinal)).ToList();
        Assert.Single(failed);
        var buttons = Descendants<Button>(list).Where(b => b.Visibility == Visibility.Visible).Select(b => b.Content as string).ToList();
        Assert.Contains("Try again", buttons);
        Assert.DoesNotContain("Show in folder", buttons);
    });

    [Fact]
    public void ReplacingAsksOnThePageBeforeAnythingStarts() => WithRigPage("Colors.Dark.xaml", (page, rig, window, folder) =>
    {
        File.WriteAllBytes(System.IO.Path.Combine(folder, "a.jpg"), [1, 2, 3]);
        rig.Page.AddFiles([MakePng(folder, "a.png")]);
        Pump(rig.Page.WhenCheckedAsync());
        rig.Page.Options.SetChosenFolder(folder);
        Pump(rig.Page.WhenCheckedAsync());
        rig.Page.Options.Collisions.Select(Lunar.Application.Conversion.Models.CollisionPolicy.Overwrite);
        Pump(rig.Page.WhenCheckedAsync());
        Settle(window);
        Assert.Equal(Visibility.Collapsed, Shown(page, "OverwriteConfirm"));

        ((Button)page.FindName("ConvertButton")).Command.Execute(null);
        PumpUntil(() => rig.Page.IsConfirmingOverwrite);
        Settle(window);

        Assert.Equal(Visibility.Visible, Shown(page, "OverwriteConfirm"));
        Assert.False(((Button)page.FindName("ConvertButton")).IsEnabled);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(System.IO.Path.Combine(folder, "a.jpg")));
        Assert.Empty(rig.Queue.Rows);

        ((Button)page.FindName("CancelReplaceButton")).Command.Execute(null);
        Settle(window);
        Assert.Equal(Visibility.Collapsed, Shown(page, "OverwriteConfirm"));
    });

    [Fact]
    public void ARefusalOfTheWholeListShowsInTheErrorBar() => WithPage("Colors.Dark.xaml", (page, model, window, folder) =>
    {
        model.AddFiles([System.IO.Path.Combine(folder, "missing-folder", "a.png")]);
        Pump(model.WhenCheckedAsync());
        Settle(window);

        var bar = (Lunar.Desktop.Controls.InlineError)page.FindName("ErrorBar");
        Assert.Equal(Visibility.Visible, bar.Visibility);
        Assert.Contains("folder", bar.Message, StringComparison.OrdinalIgnoreCase);
    });

    // FE-24: names, tab stops and tab order of the real page, in English and in Indonesian.
    [Theory]
    [InlineData("en")]
    [InlineData("id")]
    public void TheConverterPageIsNamedAndReachableByKeyboard(string language)
    {
        Lunar.Desktop.Resources.Strings.Use(language);
        try
        {
            WithPage("Colors.Dark.xaml", (_, _, window, _) => Lunar.Desktop.UITests.Accessibility.AutomationAudit.AssertAccessible(window));
        }
        finally
        {
            Lunar.Desktop.Resources.Strings.Use("en");
        }
    }

    // FE-24: Indonesian words are longer; the page must still fit the island (and nothing may be cut off).
    [Fact]
    public void TheConverterPageStillFitsTheIslandInIndonesian() => RunOnSta(() =>
    {
        Lunar.Desktop.Resources.Strings.Use("id");
        try
        {
            // The converter helper starts its own STA thread, so the check runs inside it with the language already chosen.
            WithPage("Colors.Dark.xaml", (page, _, _, _) =>
                Assert.True(page.ActualWidth <= PageWidth + 0.5 && page.ActualHeight <= PageHeight + 0.5, "the page stays inside the island"));
        }
        finally
        {
            Lunar.Desktop.Resources.Strings.Use("en");
        }
    });

    // 2026-11-18, the owner: in the open Notch the Converter page must fit without scrolling, tidy and easy to use. The Notch's page area is 648 by 228
    // DIP. Every step is checked: empty, files, format and the tweaks with their notices.
    [Fact]
    public void InTheOpenNotchEveryStepFitsWithoutScrollingWithTheActionsAtTheBottomRight() => WithPage("Colors.Dark.xaml", (page, model, window, folder) =>
    {
        window.Width = 648;
        window.Height = 228;
        Lunar.Desktop.Navigation.CompactLayout.SetIsCompact(page, true);
        Settle(window);
        Assert.True(page.IsCompact);
        var scroll = (ScrollViewer)page.FindName("PageScroll");
        var actions = (FrameworkElement)page.FindName("Actions");

        void Fits(string step)
        {
            Settle(window);
            RenderPage(page, window, "10-converter-notch-" + step);
            Assert.True(scroll.ExtentHeight <= scroll.ViewportHeight + 0.5, $"{step}: needs {scroll.ExtentHeight} in {scroll.ViewportHeight}");
            var actionsAt = actions.TranslatePoint(new Point(0, 0), page);
            Assert.True(actionsAt.Y + actions.ActualHeight <= page.ActualHeight + 0.5, $"{step}: the actions are inside the page");
            Assert.True(actions.ActualHeight <= 48, $"{step}: the actions are one short row ({actions.ActualHeight})");
            var primary = new[] { "NextButton", "ConvertButton" }.Select(n => (FrameworkElement)page.FindName(n)).First(b => b.IsVisible);
            Assert.Equal(page.ActualWidth - 40, primary.TranslatePoint(new Point(primary.ActualWidth, 0), page).X, 1); // the main action at the right, inside the page's 40 DIP side room
        }

        Fits("empty");
        model.AddFiles([MakePng(folder, "holiday-photo.png"), MakePng(folder, "receipt.png")]);
        Pump(model.WhenCheckedAsync());
        Fits("files");
        model.NextCommand.Execute(null);
        Pump(model.WhenCheckedAsync());
        Fits("format");
        Choose(model, FileFormat.Jpg);
        Fits("format-chosen");
        model.NextCommand.Execute(null);
        Pump(model.WhenCheckedAsync());
        Assert.True(model.IsTweaksStep);
        Fits("tweaks");

        Lunar.Desktop.Navigation.CompactLayout.SetIsCompact(page, false);
        window.Width = PageWidth;
        Settle(window);
        Assert.False(page.IsCompact);
        Assert.True(actions.TranslatePoint(new Point(0, 0), page).Y > scroll.TranslatePoint(new Point(0, 0), page).Y, "the Pill keeps the actions under the step");
        Assert.Equal(TextAlignment.Center, ((TextBlock)page.FindName("StartHintText")).TextAlignment); // the hint is back under the buttons
    });

    private static void RenderPage(FrameworkElement page, Window window, string name)
    {
        var dir = System.Environment.GetEnvironmentVariable("LUNAR_RENDER_DIR");
        if (string.IsNullOrEmpty(dir))
            return;
        var w = (int)window.ActualWidth;
        var h = (int)window.ActualHeight;
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(w * 2, h * 2, 192, 192, System.Windows.Media.PixelFormats.Pbgra32);
        var back = new System.Windows.Shapes.Rectangle { Width = w, Height = h, Fill = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(11, 12, 16)) };
        back.Measure(new Size(w, h));
        back.Arrange(new Rect(0, 0, w, h));
        bmp.Render(back);
        bmp.Render(page);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var file = File.Create(System.IO.Path.Combine(dir, name + ".png"));
        encoder.Save(file);
    }
}
