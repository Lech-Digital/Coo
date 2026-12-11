using Coo.Domain.Common;
using Coo.Domain.Common.Versioning;
using Coo.Domain.Households;
using Coo.Mobile.Application.CareLog;
using Coo.Mobile.Application.Households;
using Coo.Mobile.Application.Preferences;
using Coo.Mobile.Presentation.Log;
using Coo.Mobile.Presentation.Today;
using NSubstitute;

namespace Coo.Mobile.Presentation.Tests;

public sealed class LogViewModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 14, 0, 0, TimeSpan.FromHours(2));
    private static readonly HouseholdId Household = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000a1"));
    private static readonly BabyId Baby = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000b1"));
    private static readonly DeviceId Device = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000d1"));

    [Fact]
    public async Task RefreshAsync_NothingChanged_RaisesNoPropertyChanged()
    {
        // Arrange: owner's finding on the Pixel 10 — every tab visit redrew Log, even with the same data.
        var model = Model();
        await model.RefreshAsync();
        var changed = new List<string?>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act
        await model.RefreshAsync();

        // Assert
        changed.Should().BeEmpty();
    }

    [Fact]
    public async Task RefreshAsync_FirstTime_RaisesRowsAndTotals()
    {
        // Arrange
        var model = Model();
        var changed = new List<string?>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act
        await model.RefreshAsync();

        // Assert
        changed.Should().Contain([nameof(LogViewModel.Totals), nameof(LogViewModel.Title)]);
    }

    [Fact]
    public async Task RefreshAsync_Today_PutsNowAt14()
    {
        // Arrange
        var model = Model();

        // Act
        await model.RefreshAsync();

        // Assert
        model.NowAt.Should().BeApproximately(14.0 / 24, 1e-9);
    }

    [Fact]
    public async Task RefreshAsync_PastDay_HasNoNow()
    {
        // Arrange
        var model = Model();
        await model.RefreshAsync();

        // Act
        await model.PreviousCommand.ExecuteAsync(null);

        // Assert
        model.NowAt.Should().BeNull();
    }

    [Fact]
    public async Task TodayCommand_ThreeDaysBack_ShowsTodayAgain()
    {
        // Arrange
        var model = Model();
        await model.RefreshAsync();
        for (var i = 0; i < 3; i++)
            await model.PreviousCommand.ExecuteAsync(null);

        // Act
        await model.TodayCommand.ExecuteAsync(null);

        // Assert
        model.Date.Should().Be(new DateOnly(2026, 10, 1));
        model.CanGoNext.Should().BeFalse();
        model.NowAt.Should().NotBeNull();
    }

    [Fact]
    public async Task TodayCommand_DayOpenedFromStats_IsNotKeptOnTheNextVisit()
    {
        // Arrange: a day opened from Stats stays when Log appears, until "Today" is tapped.
        var model = Model();
        model.Show(new DateOnly(2026, 9, 20));
        await model.TodayCommand.ExecuteAsync(null);

        // Act
        model.ResetToToday();

        // Assert
        model.Date.Should().Be(new DateOnly(2026, 10, 1));
    }

    [Fact]
    public async Task TakeZoom_ShownFromStatsAtThreeAm_OpensAnEighthIntoTheDayOnce()
    {
        // Arrange: a tap on Stats → Sleep pattern at 3:00 on 28 September.
        var model = Model();
        model.Show(new DateOnly(2026, 9, 28), new TimeOnly(3, 0));
        model.ResetToToday();
        await model.RefreshAsync();

        // Act
        var first = model.TakeZoom();
        var second = model.TakeZoom();

        // Assert
        model.Date.Should().Be(new DateOnly(2026, 9, 28));
        first.Should().BeApproximately(3.0 / 24, 1e-9);
        second.Should().BeNull();
    }

    [Fact]
    public async Task Leave_OnAPastDay_NextVisitStartsOnToday()
    {
        // Arrange: every tab opens fresh, the Log on today.
        var model = Model();
        await model.RefreshAsync();
        await model.PreviousCommand.ExecuteAsync(null);

        // Act
        model.Leave();
        model.ResetToToday();

        // Assert
        model.Date.Should().Be(new DateOnly(2026, 10, 1));
    }

    [Fact]
    public async Task TakeZoom_ShownWithoutATime_IsNull()
    {
        // Arrange
        var model = Model();
        model.Show(new DateOnly(2026, 9, 28));
        await model.RefreshAsync();

        // Act
        var zoom = model.TakeZoom();

        // Assert
        zoom.Should().BeNull();
    }

    [Fact]
    public async Task RefreshAsync_DefaultQuietHours_ShadesBothEndsOfTheDay()
    {
        // Arrange
        var model = Model();

        // Act
        await model.RefreshAsync();

        // Assert
        model.QuietBands.Should().HaveCount(2);
        model.Hours.Should().HaveCount(25);
    }

    [Fact]
    public async Task RefreshAsync_TwentySecondsLater_RaisesNothing()
    {
        // Arrange: the owner's Pixel 10 finding — a return to Log must not redraw it.
        var time = new MovableTime(Now);
        var model = Model(time);
        await model.RefreshAsync();
        var changed = new List<string?>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        time.Now = Now.AddSeconds(20);

        // Act
        await model.RefreshAsync();

        // Assert
        changed.Should().BeEmpty();
    }

    [Fact]
    public async Task RefreshAsync_SleepRunningTwentySecondsLater_RaisesNothing()
    {
        // Arrange: reviewer's finding — a running sleep ended at the exact now, so every return to Log redrew it.
        var sleep = Coo.Domain.CareLog.CareEntry.Create(
            new EntryId(Guid.CreateVersion7(Now)), Household, Coo.Domain.CareLog.EntrySubject.Baby(Baby), new Coo.Domain.CareLog.Kinds.Sleep.SleepDetails(),
            Coo.Domain.CareLog.EntryTiming.Session(Coo.Domain.CareLog.TimeRange.Open(Now.AddMinutes(-30))), Coo.Domain.CareLog.PersonRef.ThisDevicesPerson,
            Coo.Domain.CareLog.EntrySource.Timer, new HlcStamp(2, 0, Device), Now).Value;
        var time = new MovableTime(Now.AddSeconds(5));
        var model = Model(time, [new LiveEntry(sleep)]);
        await model.RefreshAsync();
        var changed = new List<string?>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        time.Now = Now.AddSeconds(25);

        // Act
        await model.RefreshAsync();

        // Assert
        changed.Should().BeEmpty();
    }

    [Fact]
    public async Task RangeTitle_AfterRefresh_NamesToday()
    {
        // Arrange
        var model = Model();
        await model.RefreshAsync();

        // Act
        var title = model.RangeTitle(12.5 / 24, 18.5 / 24);

        // Assert
        title.Should().Contain("12:30").And.Contain("18:30");
    }

    [Fact]
    public async Task RefreshAsync_SeveralEntriesPendingDelete_HidesEachOfThem()
    {
        // Arrange: "Keep only this one" in a group of three leaves two entries waiting for their delete.
        var (a, b, c) = (Diaper(Now.AddMinutes(-30)), Diaper(Now.AddMinutes(-20)), Diaper(Now.AddMinutes(-10)));
        var model = Model(null, [new LiveEntry(a), new LiveEntry(b), new LiveEntry(c)], out var undo);
        await undo.DeleteWithUndoAsync([a.Id, c.Id], "ignored for several");

        // Act
        await model.RefreshAsync();

        // Assert
        model.Rows.Select(r => r.Id).Should().Equal(b.Id);
        undo.Dispose();
    }

    private static Coo.Domain.CareLog.CareEntry Diaper(DateTimeOffset at) =>
        Coo.Domain.CareLog.CareEntry.Create(
            new EntryId(Guid.CreateVersion7(at)), Household, Coo.Domain.CareLog.EntrySubject.Baby(Baby),
            new Coo.Domain.CareLog.Kinds.Diaper.DiaperDetails(Coo.Domain.CareLog.Kinds.Diaper.DiaperContents.Wet), Coo.Domain.CareLog.EntryTiming.Point(at),
            Coo.Domain.CareLog.PersonRef.ThisDevicesPerson, Coo.Domain.CareLog.EntrySource.Manual, new HlcStamp(2, 0, Device), Now).Value;

    private static LogViewModel Model(TimeProvider? timeProvider = null, IReadOnlyList<StoredEntry>? entries = null) => Model(timeProvider, entries, out _);

    private static LogViewModel Model(TimeProvider? timeProvider, IReadOnlyList<StoredEntry>? entries, out UndoService undo)
    {
        var households = Substitute.For<IHouseholdStore>();
        var settings = HouseholdSettings.Create(Household, VolumeUnit.Millilitres, "Europe/Amsterdam", new HlcStamp(1, 0, Device)).Value;
        var baby = BabyProfile.Create(Baby, Household, "Zosia", [], new DateOnly(2026, 5, 1), null, new HlcStamp(1, 0, Device), new DateOnly(2026, 10, 1)).Value;
        households.ListHouseholdsAsync(Arg.Any<CancellationToken>()).Returns([settings]);
        households.ListBabiesAsync(Household, Arg.Any<CancellationToken>()).Returns([baby]);
        var store = Substitute.For<ICareLogStore>();
        store.ListAsync(default, default, default, default).ReturnsForAnyArgs(entries ?? Array.Empty<StoredEntry>());
        var clock = Substitute.For<IClockFormat>();
        clock.Is24Hour.Returns(true);
        var time = timeProvider ?? new MovableTime(Now);
        var versions = Substitute.For<IVersionClock>();
        undo = new UndoService(new DeleteEntry(store, versions), new ReviseEntry(store, versions, time), new UndoFeedMerge(store, versions, time), store, time);
        var theme = new Coo.Mobile.Presentation.Theme.ThemeController(
            Substitute.For<IDevicePreferences>(), Substitute.For<Coo.Mobile.Presentation.Theme.IOsAppearance>(), time);
        return new LogViewModel(households, new GetDay(store), clock, undo, theme, time, new WhoLabelsSource(new MemorySessions(), Substitute.For<IFamilyStore>()));
    }

    private sealed class MovableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();

        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("plus2", now.Offset, "plus2", "plus2");
    }
}
