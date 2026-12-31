using Coo.Domain.CareLog;
using Coo.Domain.CareLog.Kinds.Feeding;
using Coo.Domain.CareLog.Kinds.Sleep;
using Coo.Domain.Common;
using Coo.Domain.Common.Versioning;
using Coo.Domain.Households;
using Coo.Mobile.Application.Auth;
using Coo.Mobile.Application.CareLog;
using Coo.Mobile.Application.Households;
using Coo.Mobile.Application.Insights;
using Coo.Mobile.Application.Notifications;
using Coo.Mobile.Application.Preferences;
using Coo.Mobile.Presentation.Formatting;
using Coo.Mobile.Presentation.Localization;
using Coo.Mobile.Presentation.Notifications;
using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coo.Mobile.Presentation.Tests;

/// <summary>What the notification bar shows with two parents (owner, 2026-12-31): only this phone's timers, and no reminder already answered.</summary>
[Collection(nameof(StringsState))]
public sealed class ReminderRefresherTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 14, 0, 0, TimeSpan.Zero);
    private static readonly HouseholdId Household = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000a1"));
    private static readonly BabyId Baby = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000b1"));
    private static readonly UserId Me = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000c1"));
    private static readonly UserId Partner = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000c2"));
    private static readonly DeviceId Device = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000d1"));

    private readonly ICareLogStore _store = Substitute.For<ICareLogStore>();
    private readonly IReminderSettingsStore _settings = Substitute.For<IReminderSettingsStore>();
    private readonly IReminderScheduler _scheduler = Substitute.For<IReminderScheduler>();
    private readonly IHomeWidget _widget = Substitute.For<IHomeWidget>();
    private readonly ITimerNotifications _timers = Substitute.For<ITimerNotifications>();
    private readonly ReminderRefresher _refresher;
    private long _wall = 10;

    public ReminderRefresherTests()
    {
        Strings.Use(new LanguagePreference("en"), null);
        var households = Substitute.For<IHouseholdStore>();
        households.ListHouseholdsAsync(Arg.Any<CancellationToken>())
            .Returns([HouseholdSettings.Create(Household, VolumeUnit.Millilitres, "UTC", new HlcStamp(1, 0, Device), []).Value]);
        households.ListBabiesAsync(Household, Arg.Any<CancellationToken>())
            .Returns([BabyProfile.Create(Baby, Household, "Zosia", [], new DateOnly(2026, 5, 1), null, new HlcStamp(1, 0, Device), new DateOnly(2026, 10, 1)).Value]);
        var preferences = Substitute.For<IDevicePreferences>();
        preferences.GetAppearanceAsync(Arg.Any<CancellationToken>()).Returns(AppearancePreferences.Default);
        var sessions = Substitute.For<ISessionStore>();
        sessions.GetAsync(Arg.Any<CancellationToken>())
            .Returns(new StoredSession("access", Now.AddMinutes(15), "refresh", new AccountProfile(Me, "A", "a@example.com"), Household, JoinPending: false));
        _settings.GetAsync(Arg.Any<CancellationToken>()).Returns(ReminderSettings.Off with { FeedEvery = TimeSpan.FromHours(3) });
        _scheduler.ShownAsync(Arg.Any<CancellationToken>()).Returns([]);
        _refresher = new ReminderRefresher(households, new GetToday(_store), new GetSleepPrediction(_store), _settings, preferences, _scheduler,
            _widget, _timers, Substitute.For<IClockFormat>(), new FixedTime(), null, sessions);
    }

    public void Dispose()
    {
        _refresher.Dispose();
        Strings.Use(LanguagePreference.System, null);
    }

    [Fact]
    public async Task Refresh_PartnersTimer_IsOnTheWidgetButNotInTheNotificationBar()
    {
        // Arrange
        Log(Sleep(PersonRef.User(Partner)));

        // Act
        await _refresher.RefreshAsync();

        // Assert
        _timers.Received(1).Show(Arg.Is<IReadOnlyList<RunningTimer>>(t => t.Count == 0), Arg.Any<IReadOnlyDictionary<string, string>>());
        _widget.Received(1).Show(Arg.Is<WidgetContent>(w => w.Running!.Count == 1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Refresh_MyTimer_IsInTheNotificationBar(bool beforeSync)
    {
        // Arrange: this phone's entry, before and after the server has put the account on it.
        Log(Sleep(beforeSync ? PersonRef.ThisDevicesPerson : PersonRef.User(Me)));

        // Act
        await _refresher.RefreshAsync();

        // Assert
        _timers.Received(1).Show(Arg.Is<IReadOnlyList<RunningTimer>>(t => t.Count == 1), Arg.Any<IReadOnlyDictionary<string, string>>());
    }

    [Fact]
    public async Task Refresh_PartnerFedAfterMyReminder_TakesItDown()
    {
        // Arrange
        _scheduler.ShownAsync(Arg.Any<CancellationToken>()).Returns([new ShownReminder("feed", Now.AddMinutes(-20))]);
        Log(Feed(Now.AddMinutes(-5)));

        // Act
        await _refresher.RefreshAsync();

        // Assert
        await _scheduler.Received(1).DismissAsync("feed", Arg.Any<CancellationToken>());
        (await _refresher.IsStillDueAsync("feed", Now)).Should().BeFalse();
    }

    [Fact]
    public async Task Refresh_NobodyFedSinceTheReminder_LeavesIt()
    {
        // Arrange
        _scheduler.ShownAsync(Arg.Any<CancellationToken>()).Returns([new ShownReminder("feed", Now.AddMinutes(-20))]);
        Log(Feed(Now.AddHours(-3).AddMinutes(-20)));

        // Act
        await _refresher.RefreshAsync();

        // Assert
        await _scheduler.DidNotReceive().DismissAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        (await _refresher.IsStillDueAsync("feed", Now)).Should().BeTrue();
    }

    [Fact]
    public async Task Refresh_SettingsUnreadable_StillTakesAStoppedTimerDown()
    {
        // Arrange
        Log(Feed(Now.AddMinutes(-5)));
        _settings.GetAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException());

        // Act
        await _refresher.RefreshAsync();

        // Assert
        _timers.Received(1).Show(Arg.Is<IReadOnlyList<RunningTimer>>(t => t.Count == 0), Arg.Any<IReadOnlyDictionary<string, string>>());
    }

    private void Log(params CareEntry[] entries) =>
        _store.ListAsync(Household, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns([.. entries.Select(e => new LiveEntry(e))]);

    private CareEntry Sleep(PersonRef by) => Entry(new SleepDetails(), EntryTiming.Session(TimeRange.Open(Now.AddMinutes(-30))), by);

    private CareEntry Feed(DateTimeOffset at) =>
        Entry(BottleFeed.Of(Milk.Formula, Volume.FromMillilitres(120).Value).Value, EntryTiming.Point(at), PersonRef.User(Partner));

    private CareEntry Entry(EntryDetails details, EntryTiming timing, PersonRef by) =>
        CareEntry.Create(new EntryId(Guid.CreateVersion7(Now.AddMilliseconds(++_wall))), Household, EntrySubject.Baby(Baby), details, timing, by,
            EntrySource.Manual, new HlcStamp(++_wall, 0, Device), Now).Value;

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
