using System.Text;
using System.Text.Json.Nodes;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Domain.Shared;
using Lunar.Infrastructure.Settings;
using Xunit;

namespace Lunar.Infrastructure.Tests.Settings;

// Real files in a temporary directory; nothing touches the user's %LocalAppData%\Lunar.
public sealed class JsonSettingsRepositoryTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "Lunar.Tests." + Guid.NewGuid().ToString("N"));
    private readonly RecordingLog _log = new();
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var disposable in _disposables)
            disposable.Dispose();
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string MainPath => Path.Combine(_directory, JsonSettingsRepository.FileName);

    private string BackupPath => Path.Combine(_directory, JsonSettingsRepository.BackupName);

    private string TempPath => Path.Combine(_directory, JsonSettingsRepository.TempName);

    private string CorruptPath => Path.Combine(_directory, JsonSettingsRepository.CorruptName);

    private JsonSettingsRepository Create(SettingsMigration? migration = null)
    {
        var repository = new JsonSettingsRepository(_directory, _log, migration ?? new SettingsMigration());
        _disposables.Add(repository);
        return repository;
    }

    private void WriteRaw(string path, string text) => WriteRaw(path, Encoding.UTF8.GetBytes(text));

    private void WriteRaw(string path, byte[] bytes)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllBytes(path, bytes);
    }

    private static string OutputFolder() => Path.Combine(Path.GetTempPath(), "LunarOutput");

    private static LunarSettings Custom(int offset = 30) => new()
    {
        LaunchAtStartup = true,
        Locale = "id-ID",
        Island = new IslandSettings { PreferredMonitorId = "\\\\.\\DISPLAY2", TopOffsetDip = offset },
        Appearance = new AppearanceSettings
        {
            Theme = ThemePreference.Dark,
            ReduceMotion = true,
            EyeAnimationEnabled = false,
            AutoCollapse = false
        },
        Media = new MediaSettings { PreferredSessionId = "app.music" },
        Conversion = new ConversionSettings { OutputDirectory = OutputFolder() },
        Privacy = new PrivacySettings { DiagnosticsEnabled = true },
        Usage = new UsageSettings { Enabled = true }
    };

    private static string ValidJson(int offset = 12) => $$"""
        { "schemaVersion": 1, "island": { "topOffsetDip": {{offset}} } }
        """;

    [Fact]
    public async Task MissingFileGivesDefaultsAndWritesNothing()
    {
        var result = await Create().LoadAsync(Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(SettingsRecovery.CreatedDefaults, result.Value.Recovery);
        Assert.Equal(LunarSettings.Defaults, result.Value.Settings);
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public async Task SavedSettingsRoundTripWithoutRecovery()
    {
        var repository = Create();

        var saved = await repository.SaveAsync(Custom(), Token);
        var loaded = await repository.LoadAsync(Token);

        Assert.True(saved.IsSuccess);
        Assert.True(loaded.IsSuccess);
        Assert.Equal(SettingsRecovery.None, loaded.Value.Recovery);
        Assert.Equal(Custom(), loaded.Value.Settings);
        Assert.False(File.Exists(TempPath));
    }

    [Fact]
    public async Task FileHasVersionOneAndNoByteOrderMark()
    {
        await Create().SaveAsync(Custom(), Token);

        var bytes = await File.ReadAllBytesAsync(MainPath, Token);
        var root = (JsonObject)JsonNode.Parse(bytes)!;

        Assert.False(bytes.AsSpan().StartsWith("\uFEFF"u8));
        Assert.Equal(1, (int)root["schemaVersion"]!);
        Assert.Equal("Dark", (string)root["appearance"]!["theme"]!);
    }

    [Fact]
    public async Task TheUsagePageIsOffInAFileThatPredatesItAndAWrongTypeIsRepairedToOff()
    {
        // An older file has no "usage" section: additive, so the default (off) applies and nothing is reported as repaired.
        WriteRaw(MainPath, ValidJson());
        var older = await Create().LoadAsync(Token);
        Assert.False(older.Value.Settings.Usage.Enabled);
        Assert.Equal(SettingsRecovery.None, older.Value.Recovery);

        // A value of the wrong type never turns the network feature on.
        WriteRaw(MainPath, """{ "schemaVersion": 1, "usage": { "enabled": "yes" } }""");
        var wrong = await Create().LoadAsync(Token);
        Assert.False(wrong.Value.Settings.Usage.Enabled);
        Assert.Equal(SettingsRecovery.ValuesReset, wrong.Value.Recovery);
    }

    [Fact]
    public async Task SecondSaveKeepsThePreviousFileAsBackup()
    {
        var repository = Create();
        await repository.SaveAsync(Custom(10), Token);
        await repository.SaveAsync(Custom(20), Token);

        var text = await File.ReadAllTextAsync(BackupPath, Token);
        Assert.Contains("\"topOffsetDip\": 10", text, StringComparison.Ordinal);
        Assert.Contains("\"topOffsetDip\": 20", await File.ReadAllTextAsync(MainPath, Token), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveNormalizesBeforeWriting()
    {
        var repository = Create();
        var settings = new LunarSettings { Island = new IslandSettings { TopOffsetDip = 5000 } };

        Assert.True((await repository.SaveAsync(settings, Token)).IsSuccess);
        var loaded = await repository.LoadAsync(Token);

        Assert.Equal(SettingsRecovery.None, loaded.Value.Recovery);
        Assert.Equal(8, loaded.Value.Settings.Island.TopOffsetDip);
    }

    [Fact]
    public async Task SaveRejectsNullSettings() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => Create().SaveAsync(null!, Token));

    public static TheoryData<string> CorruptContents => new()
    {
        "",
        "   ",
        "not json at all",
        "{ \"schemaVersion\": 1, ",
        "[]",
        "42",
        "null",
        "{ }",
        "{ \"schemaVersion\": 0 }",
        "{ \"schemaVersion\": \"1\" }",
        "{ \"schemaVersion\": 1 } trailing",
        "\0\0\0\u0001\u0002binary"
    };

    [Theory]
    [MemberData(nameof(CorruptContents))]
    public async Task CorruptMainFileRecoversToDefaultsAndIsKept(string content)
    {
        WriteRaw(MainPath, content);

        var result = await Create().LoadAsync(Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(SettingsRecovery.ResetToDefaults, result.Value.Recovery);
        Assert.Equal(LunarSettings.Defaults, result.Value.Settings);
        Assert.Equal(content, await File.ReadAllTextAsync(CorruptPath, Token));
        Assert.Contains(_log.Events, e => e.EventId == "settings.load.reset");
    }

    [Fact]
    public async Task OversizedFileIsTreatedAsCorrupt()
    {
        WriteRaw(MainPath, new string(' ', JsonSettingsRepository.MaxFileBytes) + ValidJson());

        var result = await Create().LoadAsync(Token);

        Assert.Equal(SettingsRecovery.ResetToDefaults, result.Value.Recovery);
    }

    [Fact]
    public async Task FileAtTheSizeLimitIsStillRead()
    {
        var json = ValidJson(15);
        WriteRaw(MainPath, json + new string(' ', JsonSettingsRepository.MaxFileBytes - json.Length));
        Assert.Equal(JsonSettingsRepository.MaxFileBytes, new FileInfo(MainPath).Length);

        var result = await Create().LoadAsync(Token);

        Assert.Equal(SettingsRecovery.None, result.Value.Recovery);
        Assert.Equal(15, result.Value.Settings.Island.TopOffsetDip);
    }

    [Fact]
    public async Task DeeplyNestedJsonIsTreatedAsCorrupt()
    {
        WriteRaw(MainPath, "{\"schemaVersion\":1,\"x\":" + new string('[', 200) + new string(']', 200) + "}");

        var result = await Create().LoadAsync(Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(SettingsRecovery.ResetToDefaults, result.Value.Recovery);
    }

    [Fact]
    public async Task CorruptMainFileFallsBackToTheBackup()
    {
        var repository = Create();
        await repository.SaveAsync(Custom(10), Token);
        await repository.SaveAsync(Custom(20), Token);
        WriteRaw(MainPath, "{ broken");

        var result = await repository.LoadAsync(Token);

        Assert.Equal(SettingsRecovery.RestoredFromBackup, result.Value.Recovery);
        Assert.Equal(10, result.Value.Settings.Island.TopOffsetDip);
        Assert.Equal("{ broken", await File.ReadAllTextAsync(CorruptPath, Token));
    }

    [Fact]
    public async Task MissingMainFileFallsBackToTheBackup()
    {
        WriteRaw(BackupPath, ValidJson(17));

        var result = await Create().LoadAsync(Token);

        Assert.Equal(SettingsRecovery.RestoredFromBackup, result.Value.Recovery);
        Assert.Equal(17, result.Value.Settings.Island.TopOffsetDip);
        Assert.False(File.Exists(CorruptPath));
    }

    [Fact]
    public async Task SavingOverACorruptFileKeepsTheLastGoodBackup()
    {
        var repository = Create();
        await repository.SaveAsync(Custom(10), Token);
        await repository.SaveAsync(Custom(20), Token); // backup now holds 10
        WriteRaw(MainPath, "{ broken");

        Assert.True((await repository.SaveAsync(Custom(30), Token)).IsSuccess);

        Assert.Contains("\"topOffsetDip\": 10", await File.ReadAllTextAsync(BackupPath, Token), StringComparison.Ordinal);
        var loaded = await repository.LoadAsync(Token);
        Assert.Equal(SettingsRecovery.None, loaded.Value.Recovery);
        Assert.Equal(30, loaded.Value.Settings.Island.TopOffsetDip);
    }

    [Fact]
    public async Task WrongTypedValueIsResetAndSiblingsAreKept()
    {
        WriteRaw(MainPath, """
            { "schemaVersion": 1, "launchAtStartup": "yes",
              "island": { "topOffsetDip": 22, "preferredMonitorId": 5 },
              "appearance": { "reduceMotion": true, "theme": "Light" } }
            """);

        var result = await Create().LoadAsync(Token);

        Assert.Equal(SettingsRecovery.ValuesReset, result.Value.Recovery);
        var settings = result.Value.Settings;
        Assert.False(settings.LaunchAtStartup);
        Assert.Null(settings.Island.PreferredMonitorId);
        Assert.Equal(22, settings.Island.TopOffsetDip);
        Assert.True(settings.Appearance.ReduceMotion);
        Assert.Equal(ThemePreference.Light, settings.Appearance.Theme);
    }

    [Theory]
    [InlineData("""{ "schemaVersion": 1, "island": 7 }""")]
    [InlineData("""{ "schemaVersion": 1, "appearance": [] }""")]
    [InlineData("""{ "schemaVersion": 1, "island": { "topOffsetDip": 9999 } }""")]
    [InlineData("""{ "schemaVersion": 1, "island": { "topOffsetDip": 1.5 } }""")]
    [InlineData("""{ "schemaVersion": 1, "appearance": { "theme": "banana" } }""")]
    [InlineData("""{ "schemaVersion": 1, "appearance": { "theme": "1" } }""")]
    [InlineData("""{ "schemaVersion": 1, "appearance": { "theme": 1 } }""")]
    [InlineData("""{ "schemaVersion": 1, "locale": "en_US" }""")]
    [InlineData("""{ "schemaVersion": 1, "conversion": { "outputDirectory": "relative\\folder" } }""")]
    [InlineData("""{ "schemaVersion": 1, "conversion": { "outputDirectory": "\\\\server\\share\\out" } }""")]
    [InlineData("""{ "schemaVersion": 1, "conversion": { "outputDirectory": "//server/share/out" } }""")]
    public async Task InvalidValuesAreReportedAsValuesReset(string json)
    {
        WriteRaw(MainPath, json);

        var result = await Create().LoadAsync(Token);

        Assert.Equal(SettingsRecovery.ValuesReset, result.Value.Recovery);
        Assert.Equal(LunarSettings.Defaults, result.Value.Settings);
        Assert.Contains(_log.Events, e => e.EventId == "settings.load.values.reset");
    }

    [Fact]
    public async Task AbsoluteOutputFolderIsAccepted()
    {
        var folder = OutputFolder();
        WriteRaw(MainPath, new JsonObject
        {
            ["schemaVersion"] = 1,
            ["conversion"] = new JsonObject { ["outputDirectory"] = folder }
        }.ToJsonString());

        var result = await Create().LoadAsync(Token);

        Assert.Equal(SettingsRecovery.None, result.Value.Recovery);
        Assert.Equal(folder, result.Value.Settings.Conversion.OutputDirectory);
    }

    [Fact]
    public async Task MissingFieldsMeanDefaultsWithoutRecovery()
    {
        WriteRaw(MainPath, """{ "schemaVersion": 1 }""");

        var result = await Create().LoadAsync(Token);

        Assert.Equal(SettingsRecovery.None, result.Value.Recovery);
        Assert.Equal(LunarSettings.Defaults, result.Value.Settings);
    }

    [Fact]
    public async Task ExplicitNullsMeanDefaultsWithoutRecovery()
    {
        WriteRaw(MainPath, """{ "schemaVersion": 1, "locale": null, "island": { "preferredMonitorId": null } }""");

        var result = await Create().LoadAsync(Token);

        Assert.Equal(SettingsRecovery.None, result.Value.Recovery);
        Assert.Equal(LunarSettings.Defaults, result.Value.Settings);
    }

    [Fact]
    public async Task UnknownFieldsAreIgnoredAndDroppedOnTheNextSave()
    {
        WriteRaw(MainPath, """{ "schemaVersion": 1, "somethingNew": { "a": 1 }, "launchAtStartup": true }""");
        var repository = Create();

        var loaded = await repository.LoadAsync(Token);
        await repository.SaveAsync(loaded.Value.Settings, Token);

        Assert.Equal(SettingsRecovery.None, loaded.Value.Recovery);
        Assert.True(loaded.Value.Settings.LaunchAtStartup);
        Assert.DoesNotContain("somethingNew", await File.ReadAllTextAsync(MainPath, Token), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FileWithByteOrderMarkIsRead()
    {
        WriteRaw(MainPath, [.. "\uFEFF"u8, .. Encoding.UTF8.GetBytes(ValidJson(44))]);

        var result = await Create().LoadAsync(Token);

        Assert.Equal(SettingsRecovery.None, result.Value.Recovery);
        Assert.Equal(44, result.Value.Settings.Island.TopOffsetDip);
    }

    [Fact]
    public async Task NewerVersionIsNeitherReadNorRewritten()
    {
        const string newer = """{ "schemaVersion": 2, "launchAtStartup": true, "future": 1 }""";
        WriteRaw(MainPath, newer);
        var repository = Create();

        var loaded = await repository.LoadAsync(Token);
        var saved = await repository.SaveAsync(Custom(), Token);

        Assert.Equal(SettingsRecovery.NewerVersionIgnored, loaded.Value.Recovery);
        Assert.Equal(LunarSettings.Defaults, loaded.Value.Settings);
        Assert.True(saved.IsFailure);
        Assert.Equal(ErrorCode.Unsupported, saved.Error!.Code);
        Assert.Equal(newer, await File.ReadAllTextAsync(MainPath, Token));
        Assert.False(File.Exists(BackupPath));
        Assert.False(File.Exists(CorruptPath));
    }

    [Fact]
    public async Task LeftoverTemporaryFileIsRemovedOnLoad()
    {
        WriteRaw(MainPath, ValidJson());
        WriteRaw(TempPath, "half written");

        await Create().LoadAsync(Token);

        Assert.False(File.Exists(TempPath));
    }

    [Fact]
    public async Task LeftoverTemporaryFileDoesNotBlockSave()
    {
        WriteRaw(TempPath, "half written");

        var saved = await Create().SaveAsync(Custom(), Token);

        Assert.True(saved.IsSuccess);
        Assert.False(File.Exists(TempPath));
    }

    [Fact]
    public async Task LockedMainFileFailsLoadAndSaveWithoutChangingIt()
    {
        WriteRaw(MainPath, ValidJson(12));
        var repository = Create();

        using (new FileStream(MainPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var loaded = await repository.LoadAsync(Token);
            var saved = await repository.SaveAsync(Custom(), Token);

            Assert.True(loaded.IsFailure);
            Assert.Equal(ErrorCode.IoFailure, loaded.Error!.Code);
            Assert.True(saved.IsFailure);
        }

        Assert.Equal(ValidJson(12), await File.ReadAllTextAsync(MainPath, Token));
        Assert.False(File.Exists(CorruptPath));
        Assert.Contains(_log.Events, e => e.EventId == "settings.load.failed" && e.Error == ErrorCode.IoFailure);
    }

    [Fact]
    public async Task FailedSaveLeavesTheOldFileIntact()
    {
        var repository = Create();
        await repository.SaveAsync(Custom(10), Token);
        var before = await File.ReadAllTextAsync(MainPath, Token);

        Result saved;
        using (new FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            saved = await repository.SaveAsync(Custom(20), Token);
        }

        Assert.True(saved.IsFailure);
        Assert.Equal(ErrorCode.IoFailure, saved.Error!.Code);
        Assert.Equal(before, await File.ReadAllTextAsync(MainPath, Token));
        Assert.Contains(_log.Events, e => e.EventId == "settings.save.failed");
    }

    [Fact]
    public async Task UnwritableFolderGivesAFailedSaveNotAnException()
    {
        // A file where the folder should be makes Directory.CreateDirectory fail.
        var blocker = Path.Combine(Path.GetTempPath(), "Lunar.Tests.Blocker." + Guid.NewGuid().ToString("N"));
        await File.WriteAllTextAsync(blocker, "x", Token);
        try
        {
            using var repository = new JsonSettingsRepository(Path.Combine(blocker, "sub"), _log);

            var saved = await repository.SaveAsync(Custom(), Token);
            var loaded = await repository.LoadAsync(Token);

            Assert.True(saved.IsFailure);
            Assert.True(loaded.IsSuccess);
            Assert.Equal(SettingsRecovery.CreatedDefaults, loaded.Value.Recovery);
        }
        finally
        {
            File.Delete(blocker);
        }
    }

    [Fact]
    public async Task CancelledTokenCancelsBothOperationsWithoutTouchingDisk()
    {
        var repository = Create();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var loaded = await repository.LoadAsync(cancelled.Token);
        var saved = await repository.SaveAsync(Custom(), cancelled.Token);

        Assert.True(loaded.IsCancelled);
        Assert.True(saved.IsCancelled);
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public async Task ConcurrentSavesNeverLeaveAPartialFile()
    {
        var repository = Create();
        var offsets = Enumerable.Range(0, 25).Select(i => i * 7).ToArray();

        var results = await Task.WhenAll(offsets.Select(o => repository.SaveAsync(Custom(o), Token)));
        var loaded = await repository.LoadAsync(Token);

        Assert.All(results, r => Assert.True(r.IsSuccess));
        Assert.Equal(SettingsRecovery.None, loaded.Value.Recovery);
        Assert.Contains(loaded.Value.Settings.Island.TopOffsetDip, offsets);
        Assert.False(File.Exists(TempPath));
    }

    [Fact]
    public async Task OlderVersionIsMigratedAndPersistedWithTheOriginalAsBackup()
    {
        var migration = new SettingsMigration(2, new Dictionary<int, Action<JsonObject>>
        {
            [1] = root =>
            {
                var legacy = (string)root["legacyTheme"]!;
                root.Remove("legacyTheme");
                root["appearance"] = new JsonObject { ["theme"] = legacy };
            }
        });
        const string v1 = """{ "schemaVersion": 1, "legacyTheme": "Light", "launchAtStartup": true }""";
        WriteRaw(MainPath, v1);
        var repository = Create(migration);

        var first = await repository.LoadAsync(Token);
        var second = await repository.LoadAsync(Token);

        Assert.Equal(SettingsRecovery.None, first.Value.Recovery);
        Assert.Equal(ThemePreference.Light, first.Value.Settings.Appearance.Theme);
        Assert.True(first.Value.Settings.LaunchAtStartup);
        Assert.Equal(first.Value.Settings, second.Value.Settings);
        Assert.Equal(2, (int)JsonNode.Parse(await File.ReadAllTextAsync(MainPath, Token))!["schemaVersion"]!);
        Assert.Equal(v1, await File.ReadAllTextAsync(BackupPath, Token));
    }

    [Fact]
    public async Task FailingMigrationStepIsRecoveredLikeACorruptFile()
    {
        var migration = new SettingsMigration(2, new Dictionary<int, Action<JsonObject>>
        {
            [1] = _ => throw new InvalidOperationException()
        });
        WriteRaw(MainPath, ValidJson());

        var result = await Create(migration).LoadAsync(Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(SettingsRecovery.ResetToDefaults, result.Value.Recovery);
    }

    [Fact]
    public async Task LogEventsCarryNoValuesOrPaths()
    {
        WriteRaw(MainPath, """
            { "schemaVersion": 1, "media": { "preferredSessionId": 5 }, "conversion": { "outputDirectory": "C:\\secret-folder" } }
            """);
        var repository = Create();
        await repository.LoadAsync(Token);
        WriteRaw(MainPath, "{ broken secret-folder");
        await repository.LoadAsync(Token);

        Assert.NotEmpty(_log.Events);
        foreach (var e in _log.Events)
        {
            var text = e.ToString();
            Assert.DoesNotContain("secret", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(_directory, text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("Settings", e.Component);
        }
    }

    [Fact]
    public async Task WorksWithoutALog()
    {
        using var repository = new JsonSettingsRepository(_directory);
        WriteRaw(MainPath, "{ broken");

        var result = await repository.LoadAsync(Token);

        Assert.Equal(SettingsRecovery.ResetToDefaults, result.Value.Recovery);
    }

    [Fact]
    public void DefaultDirectoryIsLunarUnderLocalAppData()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunar");

        Assert.Equal(expected, JsonSettingsRepository.DefaultDirectory);
    }

    private sealed class RecordingLog : IDiagnosticLog
    {
        private readonly List<DiagnosticEvent> _events = [];

        public IReadOnlyList<DiagnosticEvent> Events
        {
            get
            {
                lock (_events)
                    return [.. _events];
            }
        }

        public void Write(DiagnosticEvent diagnosticEvent)
        {
            lock (_events)
                _events.Add(diagnosticEvent);
        }
    }

    // Sprint 10 (ADR-0026, ADR-0027): additive fields. An older file looks exactly as before; a saved choice comes back; an unknown style is the Pill.
    [Fact]
    public async Task TheSprintTenAppearanceFieldsAreAdditive()
    {
        WriteRaw(MainPath, ValidJson());
        var older = await Create().LoadAsync(Token);
        Assert.Equal(IslandStyle.Pill, older.Value.Settings.Appearance.IslandStyle);
        Assert.True(older.Value.Settings.Media.ShowInPill);
        Assert.Equal(SettingsRecovery.None, older.Value.Recovery);

        var chosen = Custom() with
        {
            Appearance = Custom().Appearance with { IslandStyle = IslandStyle.Notch },
            Media = Custom().Media with { ShowInPill = false }
        };
        var repository = Create();
        Assert.True((await repository.SaveAsync(chosen, Token)).IsSuccess);
        var root = (JsonObject)JsonNode.Parse(await File.ReadAllBytesAsync(MainPath, Token))!;
        Assert.Equal("Notch", (string)root["appearance"]!["islandStyle"]!);
        Assert.False((bool)root["media"]!["showInPill"]!);
        Assert.Equal(chosen, (await repository.LoadAsync(Token)).Value.Settings);

        WriteRaw(MainPath, """{ "schemaVersion": 1, "appearance": { "islandStyle": "Oval" }, "media": { "showInPill": 1 } }""");
        var wrong = await Create().LoadAsync(Token);
        Assert.Equal(IslandStyle.Pill, wrong.Value.Settings.Appearance.IslandStyle);
        Assert.True(wrong.Value.Settings.Media.ShowInPill);
        Assert.Equal(SettingsRecovery.ValuesReset, wrong.Value.Recovery);
    }

    // Sprint 11 (ADR-0029): privacy.hideWhenDuplicated is additive and on by default. An older file loads with it on;
    // turning it off is saved and comes back; a value of the wrong type is the default (on) and reported.
    [Fact]
    public async Task TheSprintElevenHideWhenDuplicatedFieldIsAdditiveAndOnByDefault()
    {
        Assert.True(LunarSettings.Defaults.Privacy.HideWhenDuplicated);

        WriteRaw(MainPath, ValidJson());
        var older = await Create().LoadAsync(Token);
        Assert.True(older.Value.Settings.Privacy.HideWhenDuplicated);
        Assert.Equal(SettingsRecovery.None, older.Value.Recovery);

        WriteRaw(MainPath, """{ "schemaVersion": 1, "privacy": { "diagnosticsEnabled": true } }""");
        var withoutKey = await Create().LoadAsync(Token);
        Assert.True(withoutKey.Value.Settings.Privacy.HideWhenDuplicated);
        Assert.True(withoutKey.Value.Settings.Privacy.DiagnosticsEnabled);

        var off = Custom() with { Privacy = Custom().Privacy with { HideWhenDuplicated = false } };
        var repository = Create();
        Assert.True((await repository.SaveAsync(off, Token)).IsSuccess);
        var root = (JsonObject)JsonNode.Parse(await File.ReadAllBytesAsync(MainPath, Token))!;
        Assert.False((bool)root["privacy"]!["hideWhenDuplicated"]!);
        Assert.Equal(off, (await repository.LoadAsync(Token)).Value.Settings);

        WriteRaw(MainPath, """{ "schemaVersion": 1, "privacy": { "hideWhenDuplicated": "no" } }""");
        var wrong = await Create().LoadAsync(Token);
        Assert.True(wrong.Value.Settings.Privacy.HideWhenDuplicated);
        Assert.Equal(SettingsRecovery.ValuesReset, wrong.Value.Recovery);
    }

    // Sprint 18 (ADR-0051): privacy.hideInScreenshots, added the same way.
    [Fact]
    public async Task TheHideInScreenshotsFieldIsAdditiveAndOnByDefault()
    {
        WriteRaw(MainPath, ValidJson());
        var older = await Create().LoadAsync(Token);
        Assert.True(older.Value.Settings.Privacy.HideInScreenshots);
        Assert.Equal(SettingsRecovery.None, older.Value.Recovery);

        var off = Custom() with { Privacy = Custom().Privacy with { HideInScreenshots = false } };
        var repository = Create();
        Assert.True((await repository.SaveAsync(off, Token)).IsSuccess);
        Assert.Equal(off, (await repository.LoadAsync(Token)).Value.Settings);
    }

    // Sprint 12 (ADR-0031): island.hideInFullscreen, added the same way.
    [Fact]
    public async Task TheHideInFullscreenFieldIsAdditiveAndOnByDefault()
    {
        Assert.True(LunarSettings.Defaults.Island.HideInFullscreen);

        WriteRaw(MainPath, """{ "schemaVersion": 1, "island": { "topOffsetDip": 12 } }""");
        var withoutKey = await Create().LoadAsync(Token);
        Assert.True(withoutKey.Value.Settings.Island.HideInFullscreen);
        Assert.Equal(12, withoutKey.Value.Settings.Island.TopOffsetDip);
        Assert.Equal(SettingsRecovery.None, withoutKey.Value.Recovery);

        var off = Custom() with { Island = Custom().Island with { HideInFullscreen = false } };
        var repository = Create();
        Assert.True((await repository.SaveAsync(off, Token)).IsSuccess);
        var root = (JsonObject)JsonNode.Parse(await File.ReadAllBytesAsync(MainPath, Token))!;
        Assert.False((bool)root["island"]!["hideInFullscreen"]!);
        Assert.Equal(off, (await repository.LoadAsync(Token)).Value.Settings);

        WriteRaw(MainPath, """{ "schemaVersion": 1, "island": { "hideInFullscreen": 1 } }""");
        var wrong = await Create().LoadAsync(Token);
        Assert.True(wrong.Value.Settings.Island.HideInFullscreen);
        Assert.Equal(SettingsRecovery.ValuesReset, wrong.Value.Recovery);
    }
    // Sprint 13 (ADR-0036): island.activityCard, added the same way.
    [Fact]
    public async Task TheActivityCardFieldIsAdditiveAndOnByDefault()
    {
        Assert.True(LunarSettings.Defaults.Island.ActivityCard);

        WriteRaw(MainPath, """{ "schemaVersion": 1, "island": { "topOffsetDip": 12 } }""");
        var withoutKey = await Create().LoadAsync(Token);
        Assert.True(withoutKey.Value.Settings.Island.ActivityCard);
        Assert.Equal(12, withoutKey.Value.Settings.Island.TopOffsetDip);
        Assert.Equal(SettingsRecovery.None, withoutKey.Value.Recovery);

        var off = Custom() with { Island = Custom().Island with { ActivityCard = false } };
        var repository = Create();
        Assert.True((await repository.SaveAsync(off, Token)).IsSuccess);
        var root = (JsonObject)JsonNode.Parse(await File.ReadAllBytesAsync(MainPath, Token))!;
        Assert.False((bool)root["island"]!["activityCard"]!);
        Assert.Equal(off, (await repository.LoadAsync(Token)).Value.Settings);

        WriteRaw(MainPath, """{ "schemaVersion": 1, "island": { "activityCard": 1 } }""");
        var wrong = await Create().LoadAsync(Token);
        Assert.True(wrong.Value.Settings.Island.ActivityCard);
        Assert.Equal(SettingsRecovery.ValuesReset, wrong.Value.Recovery);
    }

    // Sprint 14 (ADR-0038, 0039, 0041, 0043).
    [Fact]
    public async Task TheSprint14FieldsAreAdditiveSurviveSavingAndAreRepaired()
    {
        WriteRaw(MainPath, """{ "schemaVersion": 1, "island": { "topOffsetDip": 12 } }""");
        var without = await Create().LoadAsync(Token);
        Assert.Equal(SettingsRecovery.None, without.Value.Recovery);
        Assert.Equal(LunarSettings.Defaults.Notices, without.Value.Settings.Notices);
        Assert.True(without.Value.Settings.Notices.Enabled);
        Assert.False(without.Value.Settings.Notices.Levels);
        Assert.Equal(EyesVisibility.WhileClosed, without.Value.Settings.Appearance.Eyes);
        Assert.Null(without.Value.Settings.Island.Pages);
        Assert.Null(without.Value.Settings.Island.HiddenPages);
        Assert.False(without.Value.Settings.Island.IntroductionSeen);

        var chosen = Custom() with
        {
            Notices = new NoticeSettings { Enabled = false, Levels = true },
            Appearance = Custom().Appearance with { Eyes = EyesVisibility.Never },
            Island = Custom().Island with { Pages = "Media,System,Pomodoro,Converter,Notes,Usage", HiddenPages = "Usage", IntroductionSeen = true }
        };
        var repository = Create();
        Assert.True((await repository.SaveAsync(chosen, Token)).IsSuccess);
        Assert.Equal(chosen, (await repository.LoadAsync(Token)).Value.Settings);

        WriteRaw(MainPath, """{ "schemaVersion": 1, "notices": { "enabled": "no", "levels": 1 }, "appearance": { "eyes": "Sometimes" }, "island": { "pages": "Media,Films,Media", "hiddenPages": "System,Media,Pomodoro,Converter,Notes,Usage", "introductionSeen": 1 } }""");
        var wrong = await Create().LoadAsync(Token);
        Assert.Equal(SettingsRecovery.ValuesReset, wrong.Value.Recovery);
        Assert.Equal(LunarSettings.Defaults.Notices, wrong.Value.Settings.Notices);
        Assert.Equal(EyesVisibility.WhileClosed, wrong.Value.Settings.Appearance.Eyes);
        Assert.Equal("Media,System,Pomodoro,Converter,Notes,Usage", wrong.Value.Settings.Island.Pages);
        Assert.Null(wrong.Value.Settings.Island.HiddenPages);
        Assert.False(wrong.Value.Settings.Island.IntroductionSeen);
    }

    // Sprint 15 (ADR-0044, 0045, 0046).
    [Fact]
    public async Task TheSprint15FieldsAreAdditiveSurviveSavingAndAreRepaired()
    {
        WriteRaw(MainPath, """{ "schemaVersion": 1, "island": { "topOffsetDip": 12 } }""");
        var without = await Create().LoadAsync(Token);
        Assert.Equal(SettingsRecovery.None, without.Value.Recovery);
        Assert.Equal(new NotificationSettings { Enabled = true, HideBanners = true, ShowContent = true, Explained = false }, without.Value.Settings.Notifications);
        Assert.True(without.Value.Settings.Appearance.MusicColors);
        Assert.False(without.Value.Settings.Media.LyricsAllowed); // nothing is sent before the user allows it

        var chosen = Custom() with
        {
            Notifications = new NotificationSettings { Enabled = false, HideBanners = false, ShowContent = false, Explained = true },
            Appearance = Custom().Appearance with { MusicColors = false },
            Media = Custom().Media with { LyricsAllowed = true }
        };
        var repository = Create();
        Assert.True((await repository.SaveAsync(chosen, Token)).IsSuccess);
        Assert.Equal(chosen, (await repository.LoadAsync(Token)).Value.Settings);

        WriteRaw(MainPath, """{ "schemaVersion": 1, "notifications": { "enabled": 1, "hideBanners": "x" }, "appearance": { "musicColors": "x" }, "media": { "lyricsAllowed": 1 } }""");
        var wrong = await Create().LoadAsync(Token);
        Assert.Equal(SettingsRecovery.ValuesReset, wrong.Value.Recovery);
        Assert.Equal(LunarSettings.Defaults.Notifications, wrong.Value.Settings.Notifications);
        Assert.True(wrong.Value.Settings.Appearance.MusicColors);
        Assert.False(wrong.Value.Settings.Media.LyricsAllowed);
    }

    // Sprint 18 (ADR-0049): the dock.
    [Fact]
    public async Task TheDockFieldsAreAdditiveAndDamagedKeysBecomeTheDefault()
    {
        WriteRaw(MainPath, """{ "schemaVersion": 1, "island": { "topOffsetDip": 12 } }""");
        var without = await Create().LoadAsync(Token);
        Assert.Equal(SettingsRecovery.None, without.Value.Recovery);
        Assert.Equal(new DockSettings { Enabled = false, Pins = null, Magnify = true, Transparency = 60 }, without.Value.Settings.Dock); // an update changes nothing by itself

        var chosen = Custom() with { Dock = new DockSettings { Enabled = true, Pins = @"Chrome|C:\Tools\app, two.exe", Magnify = false, Transparency = 0 } };
        var repository = Create();
        Assert.True((await repository.SaveAsync(chosen, Token)).IsSuccess);
        Assert.Equal(chosen, (await repository.LoadAsync(Token)).Value.Settings);

        WriteRaw(MainPath, """{ "schemaVersion": 1, "dock": { "enabled": 1, "pins": 3, "magnify": "x", "transparency": "x" } }""");
        var wrong = await Create().LoadAsync(Token);
        Assert.Equal(SettingsRecovery.ValuesReset, wrong.Value.Recovery);
        Assert.Equal(LunarSettings.Defaults.Dock, wrong.Value.Settings.Dock);
    }

    // Sprint 18 (ADR-0049): the parts of Lunar, the glass and the tray.
    [Fact]
    public async Task ThePartsTheGlassAndTheTrayAreAdditiveAndDamagedKeysBecomeTheDefault()
    {
        WriteRaw(MainPath, """{ "schemaVersion": 1, "island": { "topOffsetDip": 12 }, "appearance": { "theme": "Dark" } }""");
        var without = await Create().LoadAsync(Token);
        Assert.Equal(SettingsRecovery.None, without.Value.Recovery);
        Assert.True(without.Value.Settings.Island.Enabled);
        Assert.Equal(IslandSurface.Black, without.Value.Settings.Appearance.IslandSurface); // an update changes nothing by itself
        Assert.Equal(new TraySettings { Enabled = false, Corner = TrayCorner.LowerRight, Transparency = 60, Usage = true, BrowserDownloads = false, SteamDownloads = false }, without.Value.Settings.Tray);

        var chosen = Custom() with
        {
            Island = Custom().Island with { Enabled = false },
            Appearance = Custom().Appearance with { IslandSurface = IslandSurface.Glass, IslandTransparency = 15 },
            Dock = new DockSettings { Transparency = 35 },
            Tray = new TraySettings { Enabled = true, Corner = TrayCorner.UpperRight, UsageCorner = TrayCorner.UpperRight, Transparency = 85, Usage = false, BrowserDownloads = true, SteamDownloads = true }
        };
        var repository = Create();
        Assert.True((await repository.SaveAsync(chosen, Token)).IsSuccess);
        Assert.Equal(chosen, (await repository.LoadAsync(Token)).Value.Settings); // each transparency has its own value

        WriteRaw(MainPath, """{ "schemaVersion": 1, "island": { "enabled": 0 }, "appearance": { "islandSurface": "Wood", "islandTransparency": 900 }, "tray": { "corner": 1, "usageCorner": "Middle", "transparency": -4, "usage": "x" } }""");
        var wrong = await Create().LoadAsync(Token);
        Assert.Equal(SettingsRecovery.ValuesReset, wrong.Value.Recovery);
        Assert.Equal(LunarSettings.Defaults.Tray, wrong.Value.Settings.Tray);
        Assert.Equal(LunarSettings.Defaults.Appearance, wrong.Value.Settings.Appearance);
        Assert.True(wrong.Value.Settings.Island.Enabled);
    }

    // Sprint 12 (ADR-0032): the shortcut that opens the island.
    [Fact]
    public async Task TheOpenShortcutFieldsAreAdditiveAndDamagedKeysBecomeTheDefault()
    {
        WriteRaw(MainPath, """{ "schemaVersion": 1, "island": { "topOffsetDip": 12 } }""");
        var withoutKeys = await Create().LoadAsync(Token);
        Assert.True(withoutKeys.Value.Settings.Island.OpenShortcutEnabled);
        Assert.Equal("Ctrl+Alt+L", withoutKeys.Value.Settings.Island.OpenShortcut);
        Assert.Equal(SettingsRecovery.None, withoutKeys.Value.Recovery);

        var chosen = Custom() with { Island = Custom().Island with { OpenShortcutEnabled = false, OpenShortcut = "Ctrl+Shift+F8" } };
        var repository = Create();
        Assert.True((await repository.SaveAsync(chosen, Token)).IsSuccess);
        Assert.Equal(chosen, (await repository.LoadAsync(Token)).Value.Settings);

        foreach (var damaged in new[] { "\"L\"", "\"Shift+L\"", "\"\"", "7" })
        {
            WriteRaw(MainPath, $$"""{ "schemaVersion": 1, "island": { "openShortcut": {{damaged}}, "openShortcutEnabled": "yes" } }""");
            var wrong = await Create().LoadAsync(Token);
            Assert.Equal("Ctrl+Alt+L", wrong.Value.Settings.Island.OpenShortcut);
            Assert.True(wrong.Value.Settings.Island.OpenShortcutEnabled);
            Assert.Equal(SettingsRecovery.ValuesReset, wrong.Value.Recovery);
        }
    }
}
