using System.ComponentModel;
using System.Windows.Input;
using Lunar.Application.Abstractions.System;
using Lunar.Application.System;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Tray;

/// <summary>One month of the calendar behind the clock (ADR-0050, FE-84), in the order and the words of the region. UI thread only.</summary>
internal sealed class CalendarViewModel : INotifyPropertyChanged
{
    private const int Weeks = 6; // as many as the longest month needs, so the panel keeps its size

    private readonly ILocaleClock _clock;
    private DateOnly _first;

    public CalendarViewModel(ILocaleClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
        PreviousCommand = new RelayCommand(() => Go(-1));
        NextCommand = new RelayCommand(() => Go(1));
        TodayCommand = new RelayCommand(ShowToday);
        ShowToday();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ICommand PreviousCommand { get; }

    public ICommand NextCommand { get; }

    public ICommand TodayCommand { get; }

    /// <summary>The full date of today.</summary>
    public string TodayText { get; private set; } = string.Empty;

    /// <summary>The month that is shown.</summary>
    public string Title { get; private set; } = string.Empty;

    /// <summary>Another month than this one is shown.</summary>
    public bool IsElsewhere { get; private set; }

    public IReadOnlyList<string> DayNames { get; private set; } = [];

    public IReadOnlyList<CalendarDay> Days { get; private set; } = [];

    /// <summary>Back to this month. Also when the panel opens and at midnight.</summary>
    public void ShowToday()
    {
        var today = Today();
        Show(new DateOnly(today.Year, today.Month, 1));
    }

    private void Go(int months)
    {
        var index = (_first.Year * 12) + _first.Month - 1 + months;
        if (index >= 2 * 12 && index < 9998 * 12) // what a date can hold, with a month on both sides
            Show(new DateOnly(index / 12, (index % 12) + 1, 1));
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.LocalNow.DateTime);

    private void Show(DateOnly first)
    {
        _first = first;
        var culture = _clock.Culture;
        var format = culture.DateTimeFormat;
        var today = Today();
        TodayText = ClockFormat.FormatDate(_clock.LocalNow, culture);
        Title = first.ToString("MMMM yyyy", culture);
        IsElsewhere = first.Year != today.Year || first.Month != today.Month;
        DayNames = [.. Enumerable.Range(0, 7).Select(i => format.AbbreviatedDayNames[((int)format.FirstDayOfWeek + i) % 7])];
        var start = first.AddDays(-(((int)first.DayOfWeek - (int)format.FirstDayOfWeek + 7) % 7));
        Days = [.. Enumerable.Range(0, Weeks * 7).Select(i => start.AddDays(i)).Select(day =>
        {
            var name = day.ToString(format.LongDatePattern, culture);
            return new CalendarDay(day.Day.ToString(culture), day.Month == first.Month, day == today, day == today ? Strings.Format("Tray.TodayIs", name) : name);
        })];
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}

/// <param name="IsInMonth">False for the days of the months before and after that fill the first and the last week.</param>
internal sealed record CalendarDay(string Number, bool IsInMonth, bool IsToday, string AccessibleName);
