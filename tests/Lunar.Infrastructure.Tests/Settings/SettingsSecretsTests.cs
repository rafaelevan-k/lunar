using System.Text;
using System.Text.Json.Nodes;
using Lunar.Application.Settings.Models;
using Lunar.Infrastructure.Settings;
using Xunit;

namespace Lunar.Infrastructure.Tests.Settings;

// BE-28: the settings file holds only choices, never a secret. The one stored secret (the pasted usage token) lives in its own encrypted
// file and has no field here; this test fails if a field that looks like a secret is ever added to the settings.
public sealed class SettingsSecretsTests
{
    private static IEnumerable<string> Names(JsonNode? node, string path = "")
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, value) in obj)
                {
                    var full = path.Length == 0 ? name : path + "." + name;
                    yield return full;
                    foreach (var inner in Names(value, full))
                        yield return inner;
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    foreach (var inner in Names(item, path))
                        yield return inner;
                }

                break;
        }
    }

    private static LunarSettings Full() => LunarSettings.Defaults with
    {
        LaunchAtStartup = true,
        Locale = "id-ID",
        Island = new IslandSettings { PreferredMonitorId = "\\\\.\\DISPLAY2", TopOffsetDip = 12 },
        Media = new MediaSettings { PreferredSessionId = "app.example" },
        Conversion = new ConversionSettings { OutputDirectory = "C:\\Results" },
        Privacy = new PrivacySettings { DiagnosticsEnabled = true },
        Usage = new UsageSettings { Enabled = true }
    };

    [Fact]
    public void TheSettingsFileHasExactlyTheKnownChoiceFieldsAndNothingThatNamesASecret()
    {
        var json = JsonNode.Parse(Encoding.UTF8.GetString(SettingsSerializer.Write(Full(), schemaVersion: 1)))!;

        var names = Names(json).ToList();

        Assert.DoesNotContain(names, n => n.Contains("token", StringComparison.OrdinalIgnoreCase)
            || n.Contains("password", StringComparison.OrdinalIgnoreCase)
            || n.Contains("secret", StringComparison.OrdinalIgnoreCase)
            || n.Contains("credential", StringComparison.OrdinalIgnoreCase)
            || n.Contains("apikey", StringComparison.OrdinalIgnoreCase)
            || n.Contains("ssid", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("usage.enabled", names);
        // A new field is a reviewed decision: it must be added here, with a reason it is not private.
        Assert.Equal(
            [
                "appearance", "appearance.autoCollapse", "appearance.eyeAnimationEnabled", "appearance.eyes", "appearance.islandStyle", "appearance.islandSurface", "appearance.islandTransparency", "appearance.musicColors", "appearance.reduceMotion", "appearance.theme", // islandStyle: ADR-0027, a look
                "conversion", "conversion.outputDirectory",
                "dock", "dock.enabled", "dock.magnify", "dock.pins", "dock.transparency", // ADR-0049: switches, a number and only the apps the user pinned, never the open ones
                "focus", "focus.lastMinutes",
                "island", "island.activityCard", "island.enabled", "island.hiddenPages", "island.hideInFullscreen", "island.introductionSeen", "island.openShortcut", "island.openShortcutEnabled", "island.pages", "island.preferredMonitorId", "island.topOffsetDip", // ADR-0031, ADR-0032, ADR-0036: switches and a shortcut
                "launchAtStartup", "locale",
                "media", "media.lyricsAllowed", "media.preferredSessionId", "media.showInPill", // ADR-0026, ADR-0046: yes/no switches, nothing private
                "notices", "notices.enabled", "notices.levels", // ADR-0038: two switches; no device name is ever stored
                "notifications", "notifications.enabled", "notifications.explained", "notifications.hideBanners", "notifications.showContent", // ADR-0045: switches; nothing of a notification is ever stored
                "privacy", "privacy.diagnosticsEnabled", "privacy.hideInScreenshots", "privacy.hideWhenDuplicated", // ADR-0029, ADR-0051: yes/no switches, nothing private
                "recorder", "recorder.inputDeviceId", "recorder.outputDirectory",
                "schemaVersion",
                // ADR-0028: switches, a language, a shortcut, the service's name and its data-centre region. The key is never in settings.
                "translate", "translate.consented", "translate.enabled", "translate.provider", "translate.region", "translate.shortcut", "translate.target",
                "tray", "tray.browserDownloads", "tray.corner", "tray.enabled", "tray.steamDownloads", "tray.transparency", "tray.usage", "tray.usageCorner", // ADR-0049: switches, two corners and a number; nothing of a download
                "updates", "updates.check", // ADR-0025: a yes/no switch, nothing private
                "usage", "usage.enabled"
            ],
            names.Order(StringComparer.Ordinal).ToList());
    }
}
