using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.UseCases;
using Lunar.Desktop.Features.Settings;
using Lunar.Desktop.Features.Translate;
using Lunar.Desktop.Resources;
using Lunar.Desktop.UITests.Shell;
using Xunit;

namespace Lunar.Desktop.UITests.Features;

/// <summary>FE-45, ADR-0032 §5: the Settings row of the shortcut that opens the island says in words what is wrong with the keys.</summary>
public sealed class OpenShortcutSettingsTests : IDisposable
{
    private readonly DuplicateDisplayHiderTests.Repository _repository = new();
    private readonly ScreenTranslationUiTests.FakeShortcut _keys = new();
    private readonly SettingsService _settings;
    private readonly OpenIslandShortcut _shortcut;
    private readonly OpenShortcutViewModel _row;

    public OpenShortcutSettingsTests()
    {
        _settings = new SettingsService(_repository);
        _settings.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
        _shortcut = new OpenIslandShortcut(_keys, _settings);
        _row = new OpenShortcutViewModel(_settings, _shortcut, work => work());
    }

    public void Dispose()
    {
        _row.Dispose();
        _shortcut.Dispose();
        _settings.Dispose();
    }

    private async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 300 && !done(); i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(done());
    }

    private Task Start() => _shortcut.StartAsync(TestContext.Current.CancellationToken);

    private async Task Apply(string text)
    {
        _row.Text = text;
        _row.ApplyCommand.Execute(null);
        await Until(() => _row.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task ItSaysThatTheKeysWork()
    {
        await Start();
        Assert.Equal("Ctrl+Alt+L opens and closes the island.", _row.Message);
        Assert.False(_row.IsProblem);

        await Apply("alt+ctrl+k");
        Assert.Equal("Ctrl+Alt+K", _row.Text);
        Assert.Equal("Ctrl+Alt+K opens and closes the island.", _row.Message);
        Assert.Equal("Ctrl+Alt+K", _repository.Stored.Island.OpenShortcut);
    }

    [Fact]
    public async Task EachProblemHasItsOwnWordsAndRefusedKeysLeaveTheOldOnes()
    {
        await Start();
        var said = new List<string>();
        foreach (var (text, taken) in new[] { ("L", false), ("Ctrl+Alt+T", false), ("Ctrl+Alt+J", true) })
        {
            _keys.Taken = taken;
            await Apply(text);
            Assert.True(_row.IsProblem);
            Assert.Equal(taken ? text : "Ctrl+Alt+L", _row.Text); // keys that another app holds are saved, and the row says that they do not work
            said.Add(_row.Message!);
        }

        Assert.Equal([Strings.Get("Settings.OpenShortcutInvalid"), Strings.Get("Settings.OpenShortcutSame"), Strings.Get("Translate.ShortcutTaken")], said);
        Assert.Equal(3, said.Distinct().Count());
    }

    [Fact]
    public async Task TheSwitchReleasesTheKeysAndTheMessageGoes()
    {
        await Start();
        _row.ToggleCommand.Execute(null);
        await Until(() => !_row.Enabled && _row.Message is null);
        Assert.Null(_keys.Current);
        Assert.False(_row.ApplyCommand.CanExecute(null));

        _row.ToggleCommand.Execute(null);
        await Until(() => _row.Enabled && _row.Message is not null);
        Assert.NotNull(_keys.Current);
    }

    [Fact]
    public async Task TranslationCannotTakeTheKeysThatOpenTheIsland()
    {
        await Start();
        using var translate = new TranslationSettingsViewModel(_settings, new ScreenTranslationUiTests.FakeKeys(), new ScreenTranslationUiTests.FakeTranslator(),
            new ScreenTranslationUiTests.FakeShortcut(), work => work());
        translate.ShortcutText = "Ctrl+Alt+L";
        translate.ApplyShortcutCommand.Execute(null);
        await Until(() => translate.ShortcutProblem);
        Assert.Equal(Strings.Get("Translate.ShortcutUsedByIsland"), translate.ShortcutMessage);
        Assert.Equal(TranslateSettings.DefaultShortcut, _repository.Stored.Translate.Shortcut);
    }
}
