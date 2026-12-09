using Coo.Domain.CareLog;
using Coo.Domain.CareLog.Kinds.Sleep;
using Coo.Domain.Common;
using Coo.Domain.Common.Versioning;
using Coo.Mobile.Application.CareLog;
using Coo.Mobile.Application.Sync;
using NSubstitute;

namespace Coo.Mobile.Application.Tests;

/// <summary>Spec 020: "Sleeps again", merging two sleeps and undoing both. Only the outbound ports are mocked.</summary>
public sealed class SleepWakesTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 14, 0, 0, TimeSpan.FromHours(2));
    private static readonly HouseholdId Household = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000a1"));
    private static readonly BabyId Baby = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000b1"));
    private static readonly DeviceId Device = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000d1"));

    private readonly ICareLogStore _store = Substitute.For<ICareLogStore>();
    private readonly ISyncStore _sync = Substitute.For<ISyncStore>();
    private readonly IVersionClock _clock = Substitute.For<IVersionClock>();
    private readonly List<CareLogWrites> _written = [];
    private readonly List<CareEntry> _saved = [];
    private long _wall = 1_000;

    public SleepWakesTests()
    {
        _clock.NextAsync(Arg.Any<CancellationToken>()).Returns(_ => new HlcStamp(++_wall, 0, Device));
        _sync.ListRejectionsAsync(Arg.Any<HouseholdId>(), Arg.Any<CancellationToken>()).Returns([]);
        _store.WriteAllAsync(Arg.Do<CareLogWrites>(_written.Add), Arg.Any<CancellationToken>()).Returns(true);
        _store.SaveAsync(Arg.Do<CareEntry>(_saved.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task SleepAgain_EightMinutesAfterWaking_RunsOnWithTheWakeInOneSave()
    {
        // Arrange: asleep 12:00–13:52, back asleep at 14:00.
        var sleep = Stored(Sleep(Now.AddHours(-2), Now.AddMinutes(-8)));

        // Act
        var result = await Again().ExecuteAsync(sleep.Id, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        var saved = _saved.Should().ContainSingle().Which;
        saved.Timing.IsInProgress.Should().BeTrue();
        saved.Timing.OccurredAt.Should().Be(Now.AddHours(-2));
        ((SleepDetails)saved.Details).Wakes.Should().Equal(new SleepWake(Now.AddMinutes(-8), Now));
        result.Value.PreviousTiming.IsInProgress.Should().BeFalse();
        result.Value.ChangedVersion.Should().Be(saved.Version);
    }

    [Fact]
    public async Task SleepAgain_AfterTheWindow_Refuses()
    {
        // Arrange
        var sleep = Stored(Sleep(Now.AddHours(-2), Now.AddMinutes(-31)));

        // Act
        var result = await Again().ExecuteAsync(sleep.Id, CancellationToken.None);

        // Assert
        result.Error!.Code.Should().Be(SleepErrors.NotJustWoken);
        _saved.Should().BeEmpty();
    }

    [Fact]
    public async Task SleepAgain_ViewOnly_Refuses()
    {
        // Arrange
        var sleep = Stored(Sleep(Now.AddHours(-2), Now.AddMinutes(-5)));
        var access = Substitute.For<ILogAccess>();
        access.CanLogAsync(Household, Arg.Any<CancellationToken>()).Returns(false);

        // Act
        var result = await new SleepAgain(_store, _clock, new FixedTime(Now), access).ExecuteAsync(sleep.Id, CancellationToken.None);

        // Assert
        result.Error!.Code.Should().Be(ApplicationErrors.ViewOnly);
    }

    [Fact]
    public async Task Undo_AfterSleepAgain_EndsTheSleepAgainWithoutTheWake()
    {
        // Arrange
        var sleep = Stored(Sleep(Now.AddHours(-2), Now.AddMinutes(-8)));
        var receipt = (await Again().ExecuteAsync(sleep.Id, CancellationToken.None)).Value;

        // Act
        var undone = await Undo().ExecuteAsync(receipt, CancellationToken.None);

        // Assert
        undone.Should().BeTrue();
        var write = _written.Should().ContainSingle().Which;
        var back = write.Saves.Should().ContainSingle().Which;
        back.Timing.Should().Be(EntryTiming.Session(TimeRange.Create(Now.AddHours(-2), Now.AddMinutes(-8)).Value));
        ((SleepDetails)back.Details).Wakes.Should().BeEmpty();
        write.Restores.Should().BeEmpty();
    }

    [Fact]
    public async Task Undo_ChangedOnTheOtherPhoneMeanwhile_LeavesIt()
    {
        // Arrange: the other phone ended it again after "Sleeps again".
        var sleep = Stored(Sleep(Now.AddHours(-2), Now.AddMinutes(-8)));
        var receipt = (await Again().ExecuteAsync(sleep.Id, CancellationToken.None)).Value;
        sleep.Retime(EntryTiming.Session(TimeRange.Create(Now.AddHours(-2), Now.AddMinutes(1)).Value), new HlcStamp(++_wall, 0, Device), Now);

        // Act
        var undone = await Undo().ExecuteAsync(receipt, CancellationToken.None);

        // Assert
        undone.Should().BeFalse();
        _written.Should().BeEmpty();
    }

    [Fact]
    public async Task Merge_TwoSleepsTwentyMinutesApart_OneSleepWithTheGapAsAWake_InOneWrite()
    {
        // Arrange
        var first = Stored(Sleep(Now.AddHours(-3), Now.AddHours(-2), "pram"));
        var second = Stored(Sleep(Now.AddHours(-2).AddMinutes(20), Now.AddHours(-1)));

        // Act
        var result = await Merge().ExecuteAsync(second.Id, first.Id, CancellationToken.None);

        // Assert
        result.IsMerged.Should().BeTrue();
        var write = _written.Should().ContainSingle().Which;
        var merged = write.Saves.Should().ContainSingle().Which;
        merged.Id.Should().Be(first.Id);
        merged.Timing.Should().Be(EntryTiming.Session(TimeRange.Create(Now.AddHours(-3), Now.AddHours(-1)).Value));
        SleepTime.Asleep(merged, Now).Should().Be(TimeSpan.FromMinutes(100));
        SleepTime.Awake(merged, Now).Should().Be(TimeSpan.FromMinutes(20));
        write.Deletes.Should().ContainSingle().Which.Id.Should().Be(second.Id);
        write.Deletes[0].Version.Should().BeGreaterThan(merged.Version);
        result.Merged!.DeletedId.Should().Be(second.Id);
    }

    [Fact]
    public async Task Merge_TooFarApart_RefusesAndWritesNothing()
    {
        // Arrange
        var first = Stored(Sleep(Now.AddHours(-4), Now.AddHours(-3)));
        var second = Stored(Sleep(Now.AddHours(-1), Now.AddMinutes(-10)));

        // Act
        var result = await Merge().ExecuteAsync(first.Id, second.Id, CancellationToken.None);

        // Assert
        result.Refusal.Should().Be(SleepMergeRefusal.NotClose);
        _written.Should().BeEmpty();
    }

    [Fact]
    public async Task Merge_RejectedByTheServer_IsReadOnly()
    {
        // Arrange
        var first = Stored(Sleep(Now.AddHours(-3), Now.AddHours(-2)));
        var second = Stored(Sleep(Now.AddHours(-2).AddMinutes(10), Now.AddHours(-1)));
        _sync.ListRejectionsAsync(Household, Arg.Any<CancellationToken>())
            .Returns([new SyncRejection(Coo.Contracts.Sync.SyncEntityTypes.CareEntry, second.Id.Value, "x", Now)]);

        // Act
        var result = await Merge().ExecuteAsync(first.Id, second.Id, CancellationToken.None);

        // Assert
        result.Refusal.Should().Be(SleepMergeRefusal.ReadOnly);
    }

    [Fact]
    public async Task Undo_AfterMerge_RestoresBothSleeps()
    {
        // Arrange
        var first = Stored(Sleep(Now.AddHours(-3), Now.AddHours(-2), "pram"));
        var second = Stored(Sleep(Now.AddHours(-2).AddMinutes(20), Now.AddHours(-1), "cot"));
        var receipt = (await Merge().ExecuteAsync(first.Id, second.Id, CancellationToken.None)).Merged!;
        second.Delete(new HlcStamp(++_wall, 0, Device));
        _written.Clear();

        // Act
        var undone = await Undo().ExecuteAsync(receipt, CancellationToken.None);

        // Assert
        undone.Should().BeTrue();
        var write = _written.Should().ContainSingle().Which;
        var back = write.Saves.Should().ContainSingle().Which;
        back.Timing.Should().Be(EntryTiming.Session(TimeRange.Create(Now.AddHours(-3), Now.AddHours(-2)).Value));
        back.Note!.Text.Should().Be("pram");
        ((SleepDetails)back.Details).Wakes.Should().BeEmpty();
        write.Restores.Should().ContainSingle().Which.Id.Should().Be(second.Id);
    }

    [Fact]
    public void Offer_LastSleepJustEndedAndNothingRuns_OffersIt()
    {
        // Arrange
        var sleep = Sleep(Now.AddHours(-1), Now.AddMinutes(-10));
        var summary = Summary(sleep, running: []);

        // Act / Assert
        SleepsAgain.Offer(summary, Now).Should().BeSameAs(sleep);
        SleepsAgain.Offer(summary, Now.AddMinutes(21)).Should().BeNull();
        SleepsAgain.Offer(Summary(sleep, running: [Sleep(Now.AddMinutes(-2), null)]), Now).Should().BeNull();
    }

    private static TodaySummary Summary(CareEntry lastSleep, IReadOnlyList<CareEntry> running) =>
        new(running, null, null, lastSleep, null, null, [], new LocalDay(DateOnly.FromDateTime(Now.Date), Now.Date, Now.Date.AddDays(1)));

    private SleepAgain Again() => new(_store, _clock, new FixedTime(Now));

    private MergeSleeps Merge() => new(_store, _sync, _clock, new FixedTime(Now));

    private UndoSleepChange Undo() => new(_store, _clock, new FixedTime(Now));

    private CareEntry Stored(CareEntry entry)
    {
        _store.FindAsync(entry.Id, Arg.Any<CancellationToken>()).Returns(_ => new LiveEntry(entry));
        return entry;
    }

    private static long _ids;

    private CareEntry Sleep(DateTimeOffset start, DateTimeOffset? end, string? note = null) =>
        CareEntry.Create(new EntryId(Guid.CreateVersion7(start.AddMilliseconds(Interlocked.Increment(ref _ids)))), Household, EntrySubject.Baby(Baby),
            new SleepDetails(), EntryTiming.Session(TimeRange.Create(start, end).Value), PersonRef.ThisDevicesPerson, EntrySource.Manual,
            new HlcStamp(++_wall, 0, Device), Now, Note.From(note).Value).Value;

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }
}
