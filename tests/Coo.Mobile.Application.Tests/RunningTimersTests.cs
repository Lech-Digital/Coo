using Coo.Domain.CareLog;
using Coo.Domain.CareLog.Kinds.Diaper;
using Coo.Domain.CareLog.Kinds.Feeding;
using Coo.Domain.CareLog.Kinds.Pump;
using Coo.Domain.CareLog.Kinds.Sleep;
using Coo.Domain.Common;
using Coo.Domain.Common.Versioning;
using Coo.Mobile.Application.CareLog;
using NSubstitute;

namespace Coo.Mobile.Application.Tests;

/// <summary>A baby sleeps one sleep at a time: a second start is refused, and one that came by sync is not counted twice.</summary>
public sealed class RunningTimersTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly HouseholdId Household = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000a1"));
    private static readonly BabyId Baby = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000b1"));
    private static readonly BabyId Twin = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000b2"));
    private static readonly DeviceId Device = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000d1"));

    private readonly List<CareEntry> _entries = [];
    private readonly ICareLogStore _store = Substitute.For<ICareLogStore>();
    private readonly IVersionClock _clock = Substitute.For<IVersionClock>();
    private long _wall = 1;

    public RunningTimersTests()
    {
        _clock.NextAsync(Arg.Any<CancellationToken>()).Returns(_ => new HlcStamp(++_wall, 0, Device));
        _store.ListAsync(Household, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(_ => [.. _entries.Select(e => new LiveEntry(e))]);
        _store.FindAsync(Arg.Any<EntryId>(), Arg.Any<CancellationToken>())
            .Returns(call => _entries.FirstOrDefault(e => e.Id == call.Arg<EntryId>()) is { } e ? new LiveEntry(e) : null);
        _store.When(s => s.SaveAsync(Arg.Any<CareEntry>(), Arg.Any<CancellationToken>())).Do(call => Keep(call.Arg<CareEntry>()));
        _store.WriteAllAsync(Arg.Any<CareLogWrites>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var writes = call.Arg<CareLogWrites>();
            foreach (var entry in writes.Saves)
                Keep(entry);
            _entries.RemoveAll(e => writes.Deletes.Any(d => d.Id == e.Id));
            return true;
        });
    }

    [Fact]
    public async Task LogEntry_SleepWhileOneRuns_IsRefusedAndWritesNothing()
    {
        // Arrange
        _entries.Add(Make(Baby, new SleepDetails(), Open(-60)));

        // Act
        var result = await StartSleepAsync(Baby);

        // Assert
        result.Error!.Code.Should().Be(ApplicationErrors.AlreadyRunning);
        _entries.Should().ContainSingle();
    }

    [Fact]
    public async Task LogEntry_TwoTapsAtOnce_StartOneSleep()
    {
        // Act
        var results = await Task.WhenAll(StartSleepAsync(Baby), StartSleepAsync(Baby));

        // Assert
        results.Count(r => r.IsSuccess).Should().Be(1);
        _entries.Should().ContainSingle();
    }

    [Fact]
    public async Task LogEntry_SleepOfTheTwin_Starts()
    {
        // Arrange
        _entries.Add(Make(Baby, new SleepDetails(), Open(-60)));

        // Act
        var result = await StartSleepAsync(Twin);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task LogEntry_FeedOrDiaperDuringASleep_IsLogged()
    {
        // Arrange: a dream feed.
        _entries.Add(Make(Baby, new SleepDetails(), Open(-60)));

        // Act
        var feed = await LogAsync(BreastFeed.Start(BreastSide.Left, Now), null);
        var diaper = await LogAsync(new DiaperDetails(DiaperContents.Mixed), EntryTiming.Point(Now));

        // Assert
        (feed.IsSuccess, diaper.IsSuccess).Should().Be((true, true));
    }

    [Fact]
    public async Task ReviseEntry_EndingASleepThatRunsTwice_LeavesOneSleep()
    {
        // Arrange: two phones started it before they synced.
        var first = Make(Baby, new SleepDetails(), Open(-60));
        _entries.Add(first);
        _entries.Add(Make(Baby, new SleepDetails(), Open(-58)));

        // Act
        await EndAsync(first.Id, Now);

        // Assert
        _entries.Should().ContainSingle().Which.Id.Should().Be(first.Id);
        _entries[0].Timing.IsInProgress.Should().BeFalse();
    }

    [Fact]
    public async Task ReviseEntry_EndingTheLaterOfTwo_KeepsTheEarlierRunning()
    {
        // Arrange
        var first = Make(Baby, new SleepDetails(), Open(-60));
        var second = Make(Baby, new SleepDetails(), Open(-10));
        _entries.AddRange([first, second]);

        // Act
        await EndAsync(second.Id, Now);

        // Assert
        _entries.Single(e => e.Id == first.Id).Timing.IsInProgress.Should().BeTrue();
    }

    [Fact]
    public async Task ReviseEntry_ReopeningASleepWhileAnotherRuns_IsRefused()
    {
        // Arrange
        var ended = Make(Baby, new SleepDetails(), EntryTiming.Session(TimeRange.Create(Now.AddHours(-5), Now.AddHours(-4)).Value));
        _entries.AddRange([ended, Make(Baby, new SleepDetails(), Open(-60))]);

        // Act
        var result = await new ReviseEntry(_store, _clock, new FixedTime(Now)).ExecuteAsync(
            ended.Id, (e, v, now) => e.Retime(EntryTiming.Session(TimeRange.Open(Now.AddHours(-5))), v, now), CancellationToken.None);

        // Assert
        result.Error!.Code.Should().Be(ApplicationErrors.AlreadyRunning);
    }

    [Fact]
    public async Task GetToday_SleepThatRunsTwice_ShowsAndCountsItOnce()
    {
        // Arrange
        var first = Make(Baby, new SleepDetails(), Open(-60));
        _entries.AddRange([first, Make(Baby, new SleepDetails(), Open(-50))]);

        // Act
        var today = await new GetToday(_store).ExecuteAsync(Household, Baby, TimeZoneInfo.Utc, Now, CancellationToken.None);

        // Assert
        today.Running.Should().ContainSingle().Which.Id.Should().Be(first.Id);
        today.SleepSoFar.Should().Be(TimeSpan.FromHours(1));
        today.LastSleep!.Id.Should().Be(first.Id);
    }

    [Fact]
    public async Task GetToday_BottleAfterABreastFeed_KeepsTheNextSide()
    {
        // Arrange: left at ten, a bottle at eleven.
        _entries.Add(Make(Baby, BreastFeed.Start(BreastSide.Left, Now.AddHours(-2)).Complete(Now.AddMinutes(-105)).Value, null));
        _entries.Add(Make(Baby, BottleFeed.Of(Milk.Formula, Volume.FromMillilitres(90).Value).Value, EntryTiming.Point(Now.AddHours(-1))));

        // Act
        var today = await new GetToday(_store).ExecuteAsync(Household, Baby, TimeZoneInfo.Utc, Now, CancellationToken.None);

        // Assert
        today.LastFeed!.Details.Should().BeOfType<BottleFeed>();
        today.NextSide.Should().Be(BreastSide.Right);
    }

    [Fact]
    public async Task GetDay_OverlappingSleepsAndAPendingDelete_CountOnceAndNotAtAll()
    {
        // Arrange: 08:00–10:00 and the same sleep from the other phone 09:00–10:30; a diaper being deleted.
        var diaper = Make(Baby, new DiaperDetails(DiaperContents.Wet), EntryTiming.Point(Now.AddHours(-1)));
        _entries.Add(Make(Baby, new SleepDetails(), EntryTiming.Session(TimeRange.Create(Now.AddHours(-4), Now.AddHours(-2)).Value)));
        _entries.Add(Make(Baby, new SleepDetails(), EntryTiming.Session(TimeRange.Create(Now.AddHours(-3), Now.AddMinutes(-90)).Value)));
        _entries.Add(diaper);

        // Act
        var day = await new GetDay(_store).ExecuteAsync(
            Household, Baby, new DateOnly(2026, 10, 1), TimeZoneInfo.Utc, Now, CancellationToken.None, id => id == diaper.Id);

        // Assert
        day.Totals.Sleep.Should().Be(TimeSpan.FromMinutes(150));
        day.Totals.Diapers.Should().Be(0);
    }

    [Fact]
    public async Task DaysAsync_NightAcrossMidnight_LongestInDayFitsTheDaysTotal()
    {
        // Arrange: 21:00–06:00.
        var midnight = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        _entries.Add(Make(Baby, new SleepDetails(), EntryTiming.Session(TimeRange.Create(midnight.AddHours(-3), midnight.AddHours(6)).Value)));

        // Act
        var days = await new GetCareTrends(_store).DaysAsync(
            Household, Baby, new DateOnly(2026, 9, 30), new DateOnly(2026, 10, 1), TimeZoneInfo.Utc, Now, CancellationToken.None);

        // Assert
        var evening = days[new DateOnly(2026, 9, 30)];
        (evening.Sleep, evening.LongestInDay, evening.LongestSleep).Should().Be((TimeSpan.FromHours(3), TimeSpan.FromHours(3), TimeSpan.FromHours(9)));
        days[new DateOnly(2026, 10, 1)].LongestInDay.Should().Be(TimeSpan.FromHours(6));
    }

    [Fact]
    public async Task LogEntry_PumpWhileOneRuns_IsRefused()
    {
        // Arrange
        await LogAsync(new PumpDetails(), Open(-20), caregiver: true);

        // Act
        var second = await LogAsync(new PumpDetails(), Open(0), caregiver: true);

        // Assert
        second.Error!.Code.Should().Be(ApplicationErrors.AlreadyRunning);
    }

    [Fact]
    public async Task LogEntry_BreastFeedWhileOneRunsOrIsPaused_IsRefused()
    {
        // Arrange: the feed is paused, which still counts as running.
        _entries.Add(Make(Baby, BreastFeed.Start(BreastSide.Left, Now.AddMinutes(-10)).Pause(Now.AddMinutes(-2)).Value, null));

        // Act
        var second = await LogAsync(BreastFeed.Start(BreastSide.Right, Now), null);

        // Assert
        second.Error!.Code.Should().Be(ApplicationErrors.AlreadyRunning);
        _entries.Should().ContainSingle();
    }

    [Fact]
    public async Task LogEntry_TwoTapsAtOnce_StartOneBreastFeed()
    {
        // Act
        var results = await Task.WhenAll(LogAsync(BreastFeed.Start(BreastSide.Left, Now), null), LogAsync(BreastFeed.Start(BreastSide.Right, Now), null));

        // Assert
        results.Count(r => r.IsSuccess).Should().Be(1);
        _entries.Should().ContainSingle();
    }

    [Fact]
    public async Task BreastFeed_StartedOnTwoPhones_ShowsOnceAndEndsOnce()
    {
        // Arrange: both parents tapped before their phones synced.
        var first = Make(Baby, BreastFeed.Start(BreastSide.Left, Now.AddMinutes(-20)), null);
        _entries.AddRange([Make(Baby, BreastFeed.Start(BreastSide.Right, Now.AddMinutes(-19)), null), first]);

        // Act
        var today = await new GetToday(_store).ExecuteAsync(Household, Baby, TimeZoneInfo.Utc, Now, CancellationToken.None);
        await EndFeedAsync(first.Id);

        // Assert
        today.Running.Should().ContainSingle().Which.Id.Should().Be(first.Id);
        _entries.Should().ContainSingle().Which.Id.Should().Be(first.Id);
        _entries[0].Timing.IsInProgress.Should().BeFalse();
    }

    [Fact]
    public async Task BreastFeed_SecondPhonesFeedHasItsOwnSides_IsShownAndKept()
    {
        // Arrange: the later feed switched sides, so it holds something the first one does not.
        var first = Make(Baby, BreastFeed.Start(BreastSide.Left, Now.AddMinutes(-20)), null);
        var second = Make(Baby, BreastFeed.Start(BreastSide.Left, Now.AddMinutes(-19)).SwitchSide(Now.AddMinutes(-5)).Value, null);
        _entries.AddRange([first, second]);

        // Act
        var today = await new GetToday(_store).ExecuteAsync(Household, Baby, TimeZoneInfo.Utc, Now, CancellationToken.None);
        await EndFeedAsync(first.Id);

        // Assert
        today.Running.Should().HaveCount(2);
        _entries.Should().Contain(e => e.Id == second.Id);
    }

    [Fact]
    public async Task BreastFeed_OfTwins_BothRun()
    {
        // Arrange
        var twins = new[] { Make(Baby, BreastFeed.Start(BreastSide.Left, Now.AddMinutes(-5)), null), Make(Twin, BreastFeed.Start(BreastSide.Right, Now.AddMinutes(-5)), null) };
        _entries.AddRange(twins);

        // Act
        await EndFeedAsync(twins[0].Id);

        // Assert
        _entries.Single(e => e.Id == twins[1].Id).Timing.IsInProgress.Should().BeTrue();
    }

    private void Keep(CareEntry entry)
    {
        _entries.RemoveAll(e => e.Id == entry.Id);
        _entries.Add(entry);
    }

    private static EntryTiming Open(int minutes) => EntryTiming.Session(TimeRange.Open(Now.AddMinutes(minutes)));

    private Task<Result<CareEntry>> StartSleepAsync(BabyId baby) => new LogEntry(_store, _clock, new FixedTime(Now)).ExecuteAsync(
        new LogEntryCommand(Household, EntrySubject.Baby(baby), new SleepDetails(), Open(0), PersonRef.ThisDevicesPerson, EntrySource.Timer), CancellationToken.None);

    private Task<Result<CareEntry>> LogAsync(EntryDetails details, EntryTiming? timing, bool caregiver = false) =>
        new LogEntry(_store, _clock, new FixedTime(Now)).ExecuteAsync(
            new LogEntryCommand(Household, caregiver ? EntrySubject.Caregiver(PersonRef.ThisDevicesPerson) : EntrySubject.Baby(Baby),
                details, timing, PersonRef.ThisDevicesPerson, EntrySource.Manual), CancellationToken.None);

    private Task<Result<CareEntry>> EndAsync(EntryId id, DateTimeOffset at) => new ReviseEntry(_store, _clock, new FixedTime(Now)).ExecuteAsync(
        id, (e, v, now) => e.Retime(EntryTiming.Session(TimeRange.Create(((SessionTiming)e.Timing).Range.Start, at).Value), v, now), CancellationToken.None);

    private Task<Result<CareEntry>> EndFeedAsync(EntryId id) => new ReviseEntry(_store, _clock, new FixedTime(Now)).ExecuteAsync(
        id, (e, v, now) => e.Revise<BreastFeed>(d => d.Complete(Now), v, now), CancellationToken.None);

    private CareEntry Make(BabyId baby, EntryDetails details, EntryTiming? timing) => CareEntry.Create(
        new EntryId(Guid.CreateVersion7(Now.AddMilliseconds(++_wall))), Household, EntrySubject.Baby(baby), details, timing,
        PersonRef.ThisDevicesPerson, EntrySource.Manual, new HlcStamp(++_wall, 0, Device), Now).Value;

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }
}
