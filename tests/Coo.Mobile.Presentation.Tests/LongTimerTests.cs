using Coo.Domain.CareLog;
using Coo.Domain.CareLog.Kinds.Feeding;
using Coo.Domain.CareLog.Kinds.Pump;
using Coo.Domain.Common;
using Coo.Domain.Common.Versioning;
using Coo.Mobile.Application.CareLog;
using Coo.Mobile.Presentation.Localization;
using Coo.Mobile.Presentation.Today;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace Coo.Mobile.Presentation.Tests;

/// <summary>A timer stopped after more than an hour was probably forgotten: Today asks how long it really was.</summary>
[Collection(nameof(StringsState))]
public sealed class LongTimerTests
{
    private static readonly DateTimeOffset Start = new(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly HouseholdId Household = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000a1"));
    private static readonly BabyId Baby = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000b1"));
    private static readonly DeviceId Device = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000d1"));

    private readonly FakeTimeProvider _time = new(Start);
    private readonly ICareLogStore _store = Substitute.For<ICareLogStore>();
    private readonly IVersionClock _clock = Substitute.For<IVersionClock>();
    private readonly List<LongTimerCheck> _asked = [];
    private long _wall = 1;

    public LongTimerTests() => _clock.NextAsync(Arg.Any<CancellationToken>()).Returns(_ => new HlcStamp(++_wall, 0, Device));

    [Fact]
    public async Task StopBreastAsync_After20Minutes_StopsWithoutAsking()
    {
        // Arrange
        var (actions, feed) = Running(BreastFeed.Start(BreastSide.Left, Start), null, EntrySubject.Baby(Baby));
        _time.Advance(TimeSpan.FromMinutes(20));

        // Act
        await actions.StopBreastAsync(feed.Id);

        // Assert
        _asked.Should().BeEmpty();
        ((BreastFeed)feed.Details).TotalDuration.Should().Be(TimeSpan.FromMinutes(20));
    }

    [Theory]
    [InlineData(15, 15)]
    [InlineData(null, 200)]
    public async Task StopBreastAsync_After3Hours_AsksAndUsesTheAnswer(int? answer, int minutes)
    {
        // Arrange
        var (actions, feed) = Running(BreastFeed.Start(BreastSide.Left, Start), null, EntrySubject.Baby(Baby));
        _time.Advance(TimeSpan.FromMinutes(200));

        // Act
        await actions.StopBreastAsync(feed.Id);
        var stillRunning = feed.Timing.IsInProgress;
        await actions.ResolveLongTimerAsync(_asked.Single(), answer);

        // Assert
        stillRunning.Should().BeTrue();
        feed.Timing.IsInProgress.Should().BeFalse();
        ((BreastFeed)feed.Details).TotalDuration.Should().Be(TimeSpan.FromMinutes(minutes));
    }

    [Fact]
    public async Task StopBreastAsync_AnswerShorterThanTheFirstSide_KeepsAMinuteOfTheLast()
    {
        // Arrange: left for 20 minutes, then right, forgotten.
        var twoSides = BreastFeed.Start(BreastSide.Left, Start).SwitchSide(Start.AddMinutes(20)).Value;
        var (actions, feed) = Running(twoSides, null, EntrySubject.Baby(Baby));
        _time.Advance(TimeSpan.FromHours(3));

        // Act
        await actions.StopBreastAsync(feed.Id);
        await actions.ResolveLongTimerAsync(_asked.Single(), 10);

        // Assert
        ((BreastFeed)feed.Details).TotalDuration.Should().Be(TimeSpan.FromMinutes(21));
    }

    [Fact]
    public async Task RequestPumpYield_After2Hours_AsksFirstThenOpensTheYieldSheet()
    {
        // Arrange
        var (actions, pump) = Running(new PumpDetails(), EntryTiming.Session(TimeRange.Open(Start)), EntrySubject.Caregiver(PersonRef.ThisDevicesPerson));
        var sheets = new List<HomeSheet>();
        actions.SheetRequested += (_, r) => sheets.Add(r.Sheet);
        _time.Advance(TimeSpan.FromHours(2));

        // Act
        actions.RequestPumpYield(pump.Id);
        var before = sheets.Count;
        await actions.ResolveLongTimerAsync(_asked.Single(), 20);
        await actions.EndSessionAsync(pump.Id);

        // Assert
        before.Should().Be(0);
        sheets.Should().Equal(HomeSheet.PumpYield);
        ((SessionTiming)pump.Timing).Range.End.Should().Be(Start.AddMinutes(20));
    }

    private (HomeActions Actions, CareEntry Entry) Running(EntryDetails details, EntryTiming? timing, EntrySubject subject)
    {
        Strings.Use(new Coo.Mobile.Application.Preferences.LanguagePreference("en"), null);
        var entry = CareEntry.Create(new EntryId(Guid.CreateVersion7(Start)), Household, subject, details, timing,
            PersonRef.ThisDevicesPerson, EntrySource.Timer, new HlcStamp(++_wall, 0, Device), _time.GetUtcNow().AddHours(1)).Value;
        _store.FindAsync(entry.Id, Arg.Any<CancellationToken>()).Returns(new LiveEntry(entry));
        var actions = new HomeActions(new LogEntry(_store, _clock, _time), new ReviseEntry(_store, _clock, _time), _time)
        {
            Context = new HomeContext(Household, Baby),
            RunningEntry = id => id == entry.Id && entry.Timing.IsInProgress ? entry : null,
        };
        actions.LongTimerRequested += (_, check) => _asked.Add(check);
        return (actions, entry);
    }
}
