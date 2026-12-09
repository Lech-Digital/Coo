using Coo.Domain.CareLog;
using Coo.Domain.CareLog.Kinds.Sleep;
using Coo.Domain.Common;

namespace Coo.Domain.Tests.CareLog;

/// <summary>Spec 020: one sleep with short wakes in it, its time asleep, "Sleeps again" and merging two sleeps.</summary>
public sealed class SleepWakeTests
{
    private static readonly DateTimeOffset T0 = A.Now.AddHours(-5);

    private static SleepDetails Wakes(params (int From, int To)[] minutes) =>
        new SleepDetails().WithWakes(minutes.Select(m => new SleepWake(T0.AddMinutes(m.From), T0.AddMinutes(m.To)))).Value;

    private static CareEntry Sleep(int from, int? to, SleepDetails? details = null, BabyId? baby = null, string? note = null)
    {
        var entry = CareEntry.Create(A.EntryId(), A.Household, A.BabySubject(baby), details ?? new SleepDetails(),
            EntryTiming.Session(TimeRange.Create(T0.AddMinutes(from), to is { } t ? T0.AddMinutes(t) : null).Value),
            PersonRef.User(A.Parent), EntrySource.Manual, A.Stamp(), A.Now).Value;
        if (note is not null)
            entry.SetNote(Note.From(note).Value, A.Stamp());
        return entry;
    }

    // ---- Time asleep ----

    [Fact]
    public void Asleep_OneWake_LeavesTheWakeOut()
    {
        // Arrange: 0–108 with a wake 60–68.
        var sleep = Sleep(0, 108, Wakes((60, 68)));

        // Act
        var asleep = SleepTime.Asleep(sleep, A.Now);

        // Assert
        asleep.Should().Be(TimeSpan.FromMinutes(100));
        SleepTime.Awake(sleep, A.Now).Should().Be(TimeSpan.FromMinutes(8));
        SleepTime.Segments(sleep, A.Now).Should().Equal(
            new SleepSegment(T0, T0.AddMinutes(60)), new SleepSegment(T0.AddMinutes(68), T0.AddMinutes(108)));
    }

    [Fact]
    public void Asleep_NoWakes_IsTheSession()
    {
        // Arrange
        var sleep = Sleep(0, 90);

        // Act
        var segments = SleepTime.Segments(sleep, A.Now);

        // Assert
        segments.Should().ContainSingle().Which.Should().Be(new SleepSegment(T0, T0.AddMinutes(90)));
        SleepTime.Asleep(sleep, A.Now).Should().Be(TimeSpan.FromMinutes(90));
    }

    [Fact]
    public void Asleep_Running_CountsUntilNowWithoutTheWake()
    {
        // Arrange: started 0, woke 30–40, asleep again since.
        var sleep = Sleep(0, null, Wakes((30, 40)));

        // Act
        var asleep = SleepTime.Asleep(sleep, T0.AddMinutes(70));

        // Assert
        asleep.Should().Be(TimeSpan.FromMinutes(60));
    }

    [Fact]
    public void WakesWithin_WakeOutsideTheSession_IsClippedOrDropped()
    {
        // Arrange: an older phone moved the end to 50, inside the second wake, and the start to 5, inside the first.
        var sleep = Sleep(5, 50, Wakes((0, 10), (20, 25), (45, 60)));

        // Act
        var wakes = SleepTime.WakesWithin(sleep, A.Now);

        // Assert: the first is clipped to the start, the last ends the sleep and is not a wake.
        wakes.Should().Equal(new SleepWake(T0.AddMinutes(5), T0.AddMinutes(10)), new SleepWake(T0.AddMinutes(20), T0.AddMinutes(25)));
        SleepTime.Asleep(sleep, A.Now).Should().Be(TimeSpan.FromMinutes(35));
    }

    [Fact]
    public void AsleepWithin_AcrossMidnight_SplitsBySegments()
    {
        // Arrange: 22:00–06:00 local with a wake 23:50–00:20.
        var evening = new DateTimeOffset(2026, 9, 29, 22, 0, 0, TimeSpan.FromHours(2));
        var midnight = evening.AddHours(2);
        var entry = CareEntry.Create(A.EntryId(), A.Household, A.BabySubject(),
            new SleepDetails().WithWakes([new SleepWake(midnight.AddMinutes(-10), midnight.AddMinutes(20))]).Value,
            EntryTiming.Session(TimeRange.Create(evening, evening.AddHours(8)).Value), PersonRef.User(A.Parent), EntrySource.Manual, A.Stamp(), A.Now).Value;

        // Act
        var before = SleepTime.AsleepWithin(entry, evening.AddHours(-22), midnight, A.Now);
        var after = SleepTime.AsleepWithin(entry, midnight, midnight.AddDays(1), A.Now);

        // Assert
        before.Should().Be(TimeSpan.FromMinutes(110));
        after.Should().Be(TimeSpan.FromMinutes(340));
    }

    // ---- Rules ----

    [Theory]
    [InlineData(10, 10)]
    [InlineData(20, 10)]
    public void WithWakes_NoLength_Fails(int from, int to)
    {
        // Act
        var result = new SleepDetails().WithWakes([new SleepWake(T0.AddMinutes(from), T0.AddMinutes(to))]);

        // Assert
        result.Error!.Code.Should().Be(SleepErrors.WakesInvalid);
    }

    [Fact]
    public void WithWakes_Overlapping_Fails()
    {
        // Act
        var result = new SleepDetails().WithWakes([new SleepWake(T0, T0.AddMinutes(10)), new SleepWake(T0.AddMinutes(5), T0.AddMinutes(15))]);

        // Assert
        result.Error!.Code.Should().Be(SleepErrors.WakesInvalid);
    }

    [Fact]
    public void WithWakes_TooMany_Fails()
    {
        // Act
        var result = new SleepDetails().WithWakes(Enumerable.Range(0, SleepThresholds.MaxWakes + 1)
            .Select(i => new SleepWake(T0.AddMinutes(i * 2), T0.AddMinutes(i * 2 + 1))));

        // Assert
        result.Error!.Code.Should().Be(SleepErrors.WakesInvalid);
    }

    [Fact]
    public void Create_WakeOutsideTheSession_IsAccepted()
    {
        // Arrange: what an older phone pushes after moving the end before a wake it does not know (ADR 0010 §3.2).
        var details = Wakes((100, 110));

        // Act
        var created = CareEntry.Create(A.EntryId(), A.Household, A.BabySubject(), details,
            EntryTiming.Session(TimeRange.Create(T0, T0.AddMinutes(90)).Value), PersonRef.User(A.Parent), EntrySource.Manual, A.Stamp(), A.Now);

        // Assert
        created.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Equals_SameWakes_IsEqual()
    {
        // Assert
        Wakes((10, 20)).Should().Be(Wakes((10, 20)));
        Wakes((10, 20)).Should().NotBe(Wakes((10, 21)));
        Wakes((10, 20)).GetHashCode().Should().Be(Wakes((10, 20)).GetHashCode());
    }

    [Fact]
    public void SleepWake_SubMillisecondTicks_AreDropped()
    {
        // Act
        var wake = new SleepWake(T0.AddTicks(12_345), T0.AddMinutes(1).AddTicks(9));

        // Assert
        wake.Start.Should().Be(T0.AddTicks(10_000));
        wake.End.Should().Be(T0.AddMinutes(1));
    }

    // ---- Sleeps again ----

    [Fact]
    public void SleepAgain_WithinTheWindow_ReopensWithTheWake()
    {
        // Arrange: slept 0–60, back asleep at 68.
        var sleep = Sleep(0, 60);

        // Act
        var result = SleepMerge.SleepAgain(sleep, T0.AddMinutes(68));

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Details.Wakes.Should().Equal(new SleepWake(T0.AddMinutes(60), T0.AddMinutes(68)));
        result.Value.Timing.Should().Be(EntryTiming.Session(TimeRange.Open(T0)));
    }

    [Theory]
    [InlineData(30, true)]
    [InlineData(31, false)]
    public void CanSleepAgain_AtTheWindowEdge(int minutesAfter, bool expected)
    {
        // Arrange
        var sleep = Sleep(0, 60);

        // Act
        var can = SleepMerge.CanSleepAgain(sleep, T0.AddMinutes(60 + minutesAfter));

        // Assert
        can.Should().Be(expected);
        SleepThresholds.SleepsAgainWindow.Should().Be(TimeSpan.FromMinutes(30));
    }

    [Fact]
    public void SleepAgain_Running_Fails()
    {
        // Act
        var result = SleepMerge.SleepAgain(Sleep(0, null), T0.AddMinutes(10));

        // Assert
        result.Error!.Code.Should().Be(SleepErrors.NotJustWoken);
    }

    [Fact]
    public void SleepAgain_UnderAMinute_ReopensWithoutAWake()
    {
        // Arrange: "Woke up" by mistake.
        var sleep = Sleep(0, 60);

        // Act
        var result = SleepMerge.SleepAgain(sleep, T0.AddMinutes(60).AddSeconds(40));

        // Assert
        result.Value.Details.Wakes.Should().BeEmpty();
        result.Value.Timing.IsInProgress.Should().BeTrue();
    }

    [Fact]
    public void SleepAgain_Twice_KeepsBothWakesAndTheLabel()
    {
        // Arrange: a night that already has one wake, ended again at 300, asleep again at 312.
        var sleep = Sleep(0, 300, new SleepDetails(SleepKindOverride.Night).WithWakes([new SleepWake(T0.AddMinutes(100), T0.AddMinutes(110))]).Value);

        // Act
        var result = SleepMerge.SleepAgain(sleep, T0.AddMinutes(312));

        // Assert
        result.Value.Details.KindOverride.Should().Be(SleepKindOverride.Night);
        result.Value.Details.Wakes.Should().HaveCount(2);
    }

    [Fact]
    public void Reshape_SleepAgain_IsOneWriteWithOneVersion()
    {
        // Arrange
        var sleep = Sleep(0, 60);
        var again = SleepMerge.SleepAgain(sleep, T0.AddMinutes(70)).Value;
        var version = A.Stamp();

        // Act
        var result = sleep.Reshape(again.Details, again.Timing, version, T0.AddMinutes(70));

        // Assert
        result.IsSuccess.Should().BeTrue();
        sleep.Version.Should().Be(version);
        sleep.Timing.IsInProgress.Should().BeTrue();
        ((SleepDetails)sleep.Details).Wakes.Should().ContainSingle();
    }

    [Fact]
    public void Reshape_StaleVersion_ChangesNothing()
    {
        // Arrange
        var stale = A.Stamp();
        var sleep = Sleep(0, 60);
        var again = SleepMerge.SleepAgain(sleep, T0.AddMinutes(70)).Value;

        // Act
        var result = sleep.Reshape(again.Details, again.Timing, stale, T0.AddMinutes(70));

        // Assert
        result.Error!.Code.Should().Be(RecordErrors.StaleVersion);
        sleep.Timing.IsInProgress.Should().BeFalse();
    }

    // ---- Merge ----

    [Fact]
    public void Plan_TwoSleepsWithAShortGap_BecomeOneWithTheGapAsAWake()
    {
        // Arrange
        var first = Sleep(0, 60, note: "in the pram");
        var second = Sleep(68, 110, new SleepDetails(SleepKindOverride.Nap), note: "cot");

        // Act: in either order.
        var plan = SleepMerge.Plan(second, first).Plan!;

        // Assert
        plan.SurvivorId.Should().Be(first.Id);
        plan.DeletedId.Should().Be(second.Id);
        plan.Timing.Should().Be(EntryTiming.Session(TimeRange.Create(T0, T0.AddMinutes(110)).Value));
        plan.Details.Wakes.Should().Equal(new SleepWake(T0.AddMinutes(60), T0.AddMinutes(68)));
        plan.Details.KindOverride.Should().Be(SleepKindOverride.Nap);
        plan.Note!.Text.Should().Be("in the pram · cot");
        SleepTime.Asleep(plan.Details, ((SessionTiming)plan.Timing).Range, A.Now).Should().Be(TimeSpan.FromMinutes(102));
    }

    [Fact]
    public void Plan_KeepsTheWakesOfBoth()
    {
        // Arrange
        var first = Sleep(0, 60, Wakes((20, 25)));
        var second = Sleep(70, 120, Wakes((90, 95)));

        // Act
        var plan = SleepMerge.Plan(first, second).Plan!;

        // Assert
        plan.Details.Wakes.Select(w => (w.Start, w.End)).Should().Equal(
            (T0.AddMinutes(20), T0.AddMinutes(25)), (T0.AddMinutes(60), T0.AddMinutes(70)), (T0.AddMinutes(90), T0.AddMinutes(95)));
    }

    [Theory]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public void Plan_GapAtTheLimit(int gap, bool mergeable)
    {
        // Act
        var outcome = SleepMerge.Plan(Sleep(0, 60), Sleep(60 + gap, 200));

        // Assert
        outcome.IsMergeable.Should().Be(mergeable);
        if (!mergeable)
            outcome.Refusal.Should().Be(SleepMergeRefusal.NotClose);
    }

    [Fact]
    public void Plan_LaterStillRuns_MergedSleepRuns()
    {
        // Act
        var plan = SleepMerge.Plan(Sleep(0, 60), Sleep(75, null), now: T0.AddMinutes(90)).Plan!;

        // Assert
        plan.Timing.IsInProgress.Should().BeTrue();
        plan.Details.Wakes.Should().ContainSingle();
    }

    [Fact]
    public void Plan_EarlierRuns_IsRefused()
    {
        // Assert
        SleepMerge.Plan(Sleep(0, null), Sleep(10, 20)).Refusal.Should().Be(SleepMergeRefusal.Running);
    }

    [Fact]
    public void Plan_Overlapping_IsRefused()
    {
        // Assert
        SleepMerge.Plan(Sleep(0, 60), Sleep(50, 100)).Refusal.Should().Be(SleepMergeRefusal.Overlap);
    }

    [Fact]
    public void Plan_OtherBaby_IsRefused()
    {
        // Assert
        SleepMerge.Plan(Sleep(0, 60), Sleep(70, 100, baby: A.OtherBaby)).Refusal.Should().Be(SleepMergeRefusal.DifferentBaby);
    }

    [Fact]
    public void Plan_NotASleep_IsRefused()
    {
        // Assert
        SleepMerge.Plan(Sleep(0, 60), A.Diaper(T0.AddMinutes(70))).Refusal.Should().Be(SleepMergeRefusal.DifferentBaby);
    }

    [Fact]
    public void Plan_ReadOnlyOrDeleted_IsRefused()
    {
        // Arrange
        var first = Sleep(0, 60);
        var second = Sleep(70, 100);

        // Assert
        SleepMerge.Plan(first, second, e => e.Id == second.Id).Refusal.Should().Be(SleepMergeRefusal.ReadOnly);
        second.Delete(A.Stamp());
        SleepMerge.Plan(first, second).Refusal.Should().Be(SleepMergeRefusal.ReadOnly);
    }

    [Fact]
    public void Plan_LongerThanADay_IsRefused()
    {
        // Assert
        SleepMerge.Plan(Sleep(-23 * 60, -60), Sleep(-30, 70)).Refusal.Should().Be(SleepMergeRefusal.TooLong);
    }

    [Fact]
    public void Plan_NotesTooLongJoined_IsRefused()
    {
        // Assert
        SleepMerge.Plan(Sleep(0, 60, note: new string('a', 300)), Sleep(70, 100, note: new string('b', 300)))
            .Refusal.Should().Be(SleepMergeRefusal.NoteTooLong);
    }

    [Fact]
    public void Previous_FindsTheClosestMergeableSleepBefore()
    {
        // Arrange
        var far = Sleep(-200, -150);
        var near = Sleep(0, 60);
        var sleep = Sleep(80, 120);

        // Act
        var previous = SleepMerge.Previous(sleep, [far, near, sleep], A.Now);
        var next = SleepMerge.Next(near, [far, near, sleep], A.Now);

        // Assert
        previous.Should().BeSameAs(near);
        next.Should().BeSameAs(sleep);
        SleepMerge.Previous(near, [far, near, sleep], A.Now).Should().BeNull();
    }

    // ---- Insights ----

    [Fact]
    public void SleepSpan_WithAWake_LengthIsTheTimeAsleepAndPiecesSplitAtTheWake()
    {
        // Arrange
        var span = Coo.Domain.Insights.SleepSpan.Of(Sleep(0, 120, Wakes((50, 60))), A.Now)!;

        // Assert
        span.Length.Should().Be(TimeSpan.FromMinutes(110));
        span.LongestStretch.Should().Be(TimeSpan.FromMinutes(60));
        span.Pieces().Select(p => (p.Start, p.End)).Should().Equal((T0, T0.AddMinutes(50)), (T0.AddMinutes(60), T0.AddMinutes(120)));
    }

    [Fact]
    public void Measure_NightKeptAsOneSleepWithAWake_ReadsLikeTheSameNightLoggedAsTwoSleeps()
    {
        // Arrange: three nights 19:00–06:00, each with a waking 01:00–01:20, logged both ways.
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");
        var cest = TimeSpan.FromHours(2);
        var split = new List<Coo.Domain.Insights.SleepSpan>();
        var kept = new List<Coo.Domain.Insights.SleepSpan>();
        for (var d = 0; d < 3; d++)
        {
            var evening = new DateTimeOffset(2026, 9, 20 + d, 19, 0, 0, cest);
            var waking = evening.AddHours(6);
            split.Add(new(evening, waking));
            split.Add(new(waking.AddMinutes(20), evening.AddHours(11)));
            kept.Add(new(evening, evening.AddHours(11)) { Wakes = [new SleepWake(waking, waking.AddMinutes(20))] });
        }

        var from = new DateTimeOffset(2026, 9, 20, 12, 0, 0, cest);
        var to = new DateTimeOffset(2026, 9, 24, 12, 0, 0, cest);

        // Act
        var a = Coo.Domain.Insights.SleepPlanner.Measure(split, from, to, zone);
        var b = Coo.Domain.Insights.SleepPlanner.Measure(kept, from, to, zone);

        // Assert
        b.Should().Be(a);
        b.NightWakings.Should().Be(1);
        b.NightSleep.Should().Be(TimeSpan.FromMinutes(640));
    }
}
