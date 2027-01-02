using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lunar.Application.Settings.Models;

namespace Lunar.Infrastructure.Settings;

/// <summary>
/// Maps the JSON tree to <see cref="LunarSettings"/> and back. Reading is lenient per field: a missing field is its
/// default, a field of the wrong type is its default and reported through <c>valuesReset</c>, unknown fields are ignored.
/// </summary>
internal static class SettingsSerializer
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    public static LunarSettings Read(JsonObject root, out bool valuesReset)
    {
        var reset = false;
        var defaults = LunarSettings.Defaults;

        var island = Section(root, "island", ref reset);
        var appearance = Section(root, "appearance", ref reset);
        var media = Section(root, "media", ref reset);
        var conversion = Section(root, "conversion", ref reset);
        var privacy = Section(root, "privacy", ref reset);
        var usage = Section(root, "usage", ref reset);
        var recorder = Section(root, "recorder", ref reset);
        var focus = Section(root, "focus", ref reset);
        var updates = Section(root, "updates", ref reset);
        var translate = Section(root, "translate", ref reset);
        var notices = Section(root, "notices", ref reset);
        var notifications = Section(root, "notifications", ref reset);
        var dock = Section(root, "dock", ref reset);
        var tray = Section(root, "tray", ref reset);

        var settings = new LunarSettings
        {
            LaunchAtStartup = Bool(root, "launchAtStartup", defaults.LaunchAtStartup, ref reset),
            Locale = Text(root, "locale", ref reset),
            Island = new IslandSettings
            {
                Enabled = Bool(island, "enabled", defaults.Island.Enabled, ref reset),
                PreferredMonitorId = Text(island, "preferredMonitorId", ref reset),
                TopOffsetDip = Int(island, "topOffsetDip", defaults.Island.TopOffsetDip, ref reset),
                HideInFullscreen = Bool(island, "hideInFullscreen", defaults.Island.HideInFullscreen, ref reset),
                OpenShortcutEnabled = Bool(island, "openShortcutEnabled", defaults.Island.OpenShortcutEnabled, ref reset),
                OpenShortcut = Text(island, "openShortcut", ref reset) ?? defaults.Island.OpenShortcut,
                ActivityCard = Bool(island, "activityCard", defaults.Island.ActivityCard, ref reset),
                Pages = Text(island, "pages", ref reset),
                HiddenPages = Text(island, "hiddenPages", ref reset),
                IntroductionSeen = Bool(island, "introductionSeen", defaults.Island.IntroductionSeen, ref reset)
            },
            Appearance = new AppearanceSettings
            {
                Theme = Theme(appearance, ref reset),
                ReduceMotion = Bool(appearance, "reduceMotion", defaults.Appearance.ReduceMotion, ref reset),
                EyeAnimationEnabled = Bool(appearance, "eyeAnimationEnabled", defaults.Appearance.EyeAnimationEnabled, ref reset),
                AutoCollapse = Bool(appearance, "autoCollapse", defaults.Appearance.AutoCollapse, ref reset),
                IslandStyle = Name(appearance, "islandStyle", defaults.Appearance.IslandStyle, ref reset),
                Eyes = Name(appearance, "eyes", defaults.Appearance.Eyes, ref reset),
                MusicColors = Bool(appearance, "musicColors", defaults.Appearance.MusicColors, ref reset),
                IslandSurface = Name(appearance, "islandSurface", defaults.Appearance.IslandSurface, ref reset),
                IslandTransparency = Int(appearance, "islandTransparency", defaults.Appearance.IslandTransparency, ref reset)
            },
            Media = new MediaSettings
            {
                PreferredSessionId = Text(media, "preferredSessionId", ref reset),
                ShowInPill = Bool(media, "showInPill", defaults.Media.ShowInPill, ref reset),
                LyricsAllowed = Bool(media, "lyricsAllowed", defaults.Media.LyricsAllowed, ref reset)
            },
            Conversion = new ConversionSettings { OutputDirectory = Text(conversion, "outputDirectory", ref reset) },
            Privacy = new PrivacySettings
            {
                DiagnosticsEnabled = Bool(privacy, "diagnosticsEnabled", defaults.Privacy.DiagnosticsEnabled, ref reset),
                HideWhenDuplicated = Bool(privacy, "hideWhenDuplicated", defaults.Privacy.HideWhenDuplicated, ref reset),
                HideInScreenshots = Bool(privacy, "hideInScreenshots", defaults.Privacy.HideInScreenshots, ref reset)
            },
            Usage = new UsageSettings { Enabled = Bool(usage, "enabled", defaults.Usage.Enabled, ref reset) },
            Recorder = new RecorderSettings
            {
                OutputDirectory = Text(recorder, "outputDirectory", ref reset),
                InputDeviceId = Text(recorder, "inputDeviceId", ref reset)
            },
            Focus = new FocusSettings { LastMinutes = Int(focus, "lastMinutes", defaults.Focus.LastMinutes, ref reset) },
            Notices = new NoticeSettings
            {
                Enabled = Bool(notices, "enabled", defaults.Notices.Enabled, ref reset),
                Levels = Bool(notices, "levels", defaults.Notices.Levels, ref reset)
            },
            Notifications = new NotificationSettings
            {
                Enabled = Bool(notifications, "enabled", defaults.Notifications.Enabled, ref reset),
                HideBanners = Bool(notifications, "hideBanners", defaults.Notifications.HideBanners, ref reset),
                ShowContent = Bool(notifications, "showContent", defaults.Notifications.ShowContent, ref reset),
                Explained = Bool(notifications, "explained", defaults.Notifications.Explained, ref reset)
            },
            Updates = new UpdateSettings { Check = Bool(updates, "check", defaults.Updates.Check, ref reset) },
            Translate = new TranslateSettings
            {
                Enabled = Bool(translate, "enabled", defaults.Translate.Enabled, ref reset),
                Target = Text(translate, "target", ref reset) is null ? null : Name(translate, "target", Lunar.Application.Abstractions.Translate.TranslationLanguage.English, ref reset),
                Shortcut = Text(translate, "shortcut", ref reset) ?? defaults.Translate.Shortcut,
                Provider = Text(translate, "provider", ref reset) ?? defaults.Translate.Provider,
                Region = Text(translate, "region", ref reset),
                Consented = Bool(translate, "consented", defaults.Translate.Consented, ref reset)
            },
            Dock = new DockSettings
            {
                Enabled = Bool(dock, "enabled", defaults.Dock.Enabled, ref reset),
                Pins = Text(dock, "pins", ref reset),
                Magnify = Bool(dock, "magnify", defaults.Dock.Magnify, ref reset),
                Transparency = Int(dock, "transparency", defaults.Dock.Transparency, ref reset)
            },
            Tray = new TraySettings
            {
                Enabled = Bool(tray, "enabled", defaults.Tray.Enabled, ref reset),
                Corner = Name(tray, "corner", defaults.Tray.Corner, ref reset),
                UsageCorner = Name(tray, "usageCorner", defaults.Tray.UsageCorner, ref reset),
                Transparency = Int(tray, "transparency", defaults.Tray.Transparency, ref reset),
                Usage = Bool(tray, "usage", defaults.Tray.Usage, ref reset),
                BrowserDownloads = Bool(tray, "browserDownloads", defaults.Tray.BrowserDownloads, ref reset),
                SteamDownloads = Bool(tray, "steamDownloads", defaults.Tray.SteamDownloads, ref reset)
            }
        };

        valuesReset = reset;
        return settings;
    }

    /// <summary>UTF-8 without a byte-order mark.</summary>
    public static byte[] Write(LunarSettings settings, int schemaVersion)
    {
        var root = new JsonObject
        {
            [SettingsMigration.VersionProperty] = schemaVersion,
            ["launchAtStartup"] = settings.LaunchAtStartup,
            ["locale"] = settings.Locale,
            ["island"] = new JsonObject
            {
                ["enabled"] = settings.Island.Enabled,
                ["preferredMonitorId"] = settings.Island.PreferredMonitorId,
                ["topOffsetDip"] = settings.Island.TopOffsetDip,
                ["hideInFullscreen"] = settings.Island.HideInFullscreen,
                ["openShortcutEnabled"] = settings.Island.OpenShortcutEnabled,
                ["openShortcut"] = settings.Island.OpenShortcut,
                ["activityCard"] = settings.Island.ActivityCard,
                ["pages"] = settings.Island.Pages,
                ["hiddenPages"] = settings.Island.HiddenPages,
                ["introductionSeen"] = settings.Island.IntroductionSeen
            },
            ["appearance"] = new JsonObject
            {
                ["theme"] = settings.Appearance.Theme.ToString(),
                ["reduceMotion"] = settings.Appearance.ReduceMotion,
                ["eyeAnimationEnabled"] = settings.Appearance.EyeAnimationEnabled,
                ["autoCollapse"] = settings.Appearance.AutoCollapse,
                ["islandStyle"] = settings.Appearance.IslandStyle.ToString(),
                ["eyes"] = settings.Appearance.Eyes.ToString(),
                ["musicColors"] = settings.Appearance.MusicColors,
                ["islandSurface"] = settings.Appearance.IslandSurface.ToString(),
                ["islandTransparency"] = settings.Appearance.IslandTransparency
            },
            ["media"] = new JsonObject
            {
                ["preferredSessionId"] = settings.Media.PreferredSessionId,
                ["showInPill"] = settings.Media.ShowInPill,
                ["lyricsAllowed"] = settings.Media.LyricsAllowed
            },
            ["conversion"] = new JsonObject { ["outputDirectory"] = settings.Conversion.OutputDirectory },
            ["privacy"] = new JsonObject
            {
                ["diagnosticsEnabled"] = settings.Privacy.DiagnosticsEnabled,
                ["hideWhenDuplicated"] = settings.Privacy.HideWhenDuplicated,
                ["hideInScreenshots"] = settings.Privacy.HideInScreenshots
            },
            ["usage"] = new JsonObject { ["enabled"] = settings.Usage.Enabled },
            ["recorder"] = new JsonObject
            {
                ["outputDirectory"] = settings.Recorder.OutputDirectory,
                ["inputDeviceId"] = settings.Recorder.InputDeviceId
            },
            ["focus"] = new JsonObject { ["lastMinutes"] = settings.Focus.LastMinutes },
            ["notices"] = new JsonObject
            {
                ["enabled"] = settings.Notices.Enabled,
                ["levels"] = settings.Notices.Levels
            },
            ["notifications"] = new JsonObject
            {
                ["enabled"] = settings.Notifications.Enabled,
                ["hideBanners"] = settings.Notifications.HideBanners,
                ["showContent"] = settings.Notifications.ShowContent,
                ["explained"] = settings.Notifications.Explained
            },
            ["updates"] = new JsonObject { ["check"] = settings.Updates.Check },
            ["translate"] = new JsonObject
            {
                ["enabled"] = settings.Translate.Enabled,
                ["target"] = settings.Translate.Target?.ToString(),
                ["shortcut"] = settings.Translate.Shortcut,
                ["provider"] = settings.Translate.Provider,
                ["region"] = settings.Translate.Region,
                ["consented"] = settings.Translate.Consented
            },
            ["dock"] = new JsonObject
            {
                ["enabled"] = settings.Dock.Enabled,
                ["pins"] = settings.Dock.Pins,
                ["magnify"] = settings.Dock.Magnify,
                ["transparency"] = settings.Dock.Transparency
            },
            ["tray"] = new JsonObject
            {
                ["enabled"] = settings.Tray.Enabled,
                ["corner"] = settings.Tray.Corner.ToString(),
                ["usageCorner"] = settings.Tray.UsageCorner.ToString(),
                ["transparency"] = settings.Tray.Transparency,
                ["usage"] = settings.Tray.Usage,
                ["browserDownloads"] = settings.Tray.BrowserDownloads,
                ["steamDownloads"] = settings.Tray.SteamDownloads
            }
        };

        return new UTF8Encoding(false).GetBytes(root.ToJsonString(WriteOptions));
    }

    private static JsonObject? Section(JsonObject root, string name, ref bool reset)
    {
        var node = root[name];
        if (node is null)
            return null;
        if (node is JsonObject section)
            return section;

        reset = true;
        return null;
    }

    private static bool Bool(JsonObject? owner, string name, bool fallback, ref bool reset)
    {
        var node = owner?[name];
        if (node is null)
            return fallback;
        if (node is JsonValue value && value.TryGetValue<bool>(out var result))
            return result;

        reset = true;
        return fallback;
    }

    private static int Int(JsonObject? owner, string name, int fallback, ref bool reset)
    {
        var node = owner?[name];
        if (node is null)
            return fallback;
        if (node is JsonValue value && value.TryGetValue<int>(out var result))
            return result;

        reset = true;
        return fallback;
    }

    private static string? Text(JsonObject? owner, string name, ref bool reset)
    {
        var node = owner?[name];
        if (node is null)
            return null;
        if (node is JsonValue value && value.TryGetValue<string>(out var result))
            return result;

        reset = true;
        return null;
    }

    /// <summary>An enum stored by name; a missing field is the default, an unknown or numeric one is the default and reported.</summary>
    private static T Name<T>(JsonObject? owner, string field, T fallback, ref bool reset)
        where T : struct, Enum
    {
        var text = Text(owner, field, ref reset);
        if (text is null)
            return fallback;
        if (text.Length > 0 && char.IsAsciiLetter(text[0]) && Enum.TryParse<T>(text, ignoreCase: true, out var value) && Enum.IsDefined(value))
            return value;

        reset = true;
        return fallback;
    }

    private static ThemePreference Theme(JsonObject? appearance, ref bool reset)
    {
        var text = Text(appearance, "theme", ref reset);
        if (text is null)
            return LunarSettings.Defaults.Appearance.Theme;

        // Names only: Enum.TryParse would also accept numeric strings such as "1".
        if (text.Length > 0 && char.IsAsciiLetter(text[0])
            && Enum.TryParse<ThemePreference>(text, ignoreCase: true, out var theme)
            && Enum.IsDefined(theme))
        {
            return theme;
        }

        reset = true;
        return LunarSettings.Defaults.Appearance.Theme;
    }
}
