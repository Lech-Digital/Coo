using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coo.Mobile.Application.Households;
using Coo.Mobile.Application.Insights;
using Coo.Mobile.Application.Preferences;
using Coo.Mobile.Presentation.Formatting;
using Coo.Mobile.Presentation.Localization;
using Coo.Mobile.Presentation.Theme;
using Coo.Mobile.Presentation.Today;

namespace Coo.Mobile.Presentation.Log;

/// <summary>
/// Stats → Sleep pattern (owner, 2026-11-06): the last 7, 14 or 30 days as columns side by side, noon to noon, with
/// sleep and feeds, so the rhythm shows by eye; and in words, when her longest sleep usually starts and how long it lasts.
/// </summary>
public sealed partial class SleepPatternViewModel(IHouseholdStore households, GetSleepPattern pattern, IClockFormat clock, TimeProvider time) : ObservableObject
{
    public static readonly IReadOnlyList<int> Periods = [7, 14, 30];

    [ObservableProperty]
    private int _days = 7;

    [ObservableProperty]
    private SleepPattern? _pattern;

    /// <summary>"Her longest sleep usually starts around 7:10 PM and lasts about 5 h 40 m", or how to get there.</summary>
    [ObservableProperty]
    private string _summary = "";

    [ObservableProperty]
    private bool _feedsShown = true;

    [ObservableProperty]
    private bool _diapersShown = true;

    [RelayCommand]
    private async Task SetDaysAsync(int days)
    {
        if (Days == days)
            return;
        Days = days;
        await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        var household = (await households.ListHouseholdsAsync(CancellationToken.None)).FirstOrDefault(h => !h.IsDeleted);
        if (household is null)
            return;
        var baby = (await households.ListBabiesAsync(household.Id, CancellationToken.None)).FirstOrDefault(b => !b.IsDeleted);
        if (baby is null || !baby.IsBorn)
        {
            (Pattern, Summary) = (null, "");
            return;
        }

        FeedsShown = KindVisibility.IsShown(household, "feeding");
        DiapersShown = KindVisibility.IsShown(household, "diaper");
        var zone = Coo.Mobile.Application.CareLog.DayMath.Zone(household.TimeZoneId, time.LocalTimeZone);
        var result = await pattern.ExecuteAsync(household.Id, baby.Id, Days, zone, time.GetLocalNow(), CancellationToken.None);
        // The same pattern again (records compare their days by value) raises no change, so Stats does not redraw.
        if (!Equals(Pattern, result))
            Pattern = result;
        Summary = Describe(result, baby.Name, new Formats(clock.Is24Hour, household.VolumeUnit));
    }

    /// <summary>
    /// The moment a tap on the chart points at: a column runs from noon on its evening to noon the next day, so the
    /// lower half falls on the day after. Rounded to the minute.
    /// </summary>
    /// <param name="fraction">How far down the column, 0 at the top (noon) to 1 at the bottom (the next noon).</param>
    public static (DateOnly Day, TimeOnly Time) MomentAt(DateOnly evening, double fraction)
    {
        var minutes = (int)Math.Round(Math.Clamp(fraction, 0, 1) * 24 * 60);
        var local = evening.ToDateTime(new TimeOnly(12, 0)).AddMinutes(Math.Min(minutes, (24 * 60) - 1));
        return (DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local));
    }

    /// <summary>The pattern in one sentence; how many days it needs while there are too few.</summary>
    public static string Describe(SleepPattern pattern, string name, Formats formats)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(formats);
        return pattern is { UsualLongestStart: { } start, UsualLongest: { } length }
            ? Strings.Format("Pattern.Usual", name, formats.Time(start), Formats.Duration(length))
            : Strings.Format("Pattern.Empty", GetSleepPattern.DaysToSummarise);
    }
}
