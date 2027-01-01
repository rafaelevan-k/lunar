using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Domain.Shared;

namespace Lunar.Desktop.Features.Settings;

/// <summary>
/// A setting on a slider. It is saved while the slider moves, so the result can be seen at once: one save at a time, and while it runs only the newest
/// value waits. UI thread only.
/// </summary>
internal sealed class SettingLevel(SettingsService settings, Func<LunarSettings, int> read, Func<LunarSettings, int, LunarSettings> write, int min, int max,
    Action<Result> saved, CancellationToken lifetime)
{
    private int? _wanted;

    /// <summary>What the slider shows: the newest wish, or what is saved.</summary>
    public int Value => _wanted ?? read(settings.Current);

    /// <summary>The save that runs now has ended, also for the values that came meanwhile; for tests.</summary>
    internal Task Saving { get; private set; } = Task.CompletedTask;

    public void Ask(double value)
    {
        var wanted = (int)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), min, max);
        if (wanted == Value || settings.IsReadOnly)
            return;
        var running = _wanted is not null;
        _wanted = wanted;
        if (!running)
            Saving = SaveAsync();
    }

    private async Task SaveAsync()
    {
        while (_wanted is { } wanted)
        {
            var result = await settings.UpdateAsync(s => write(s, wanted), lifetime);
            if (_wanted == wanted || result.IsFailure)
                _wanted = null; // after a failure the slider goes back to what is saved
            if (!result.IsCancelled)
                saved(result);
        }
    }
}
