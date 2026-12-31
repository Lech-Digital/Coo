using Coo.Domain.CareLog;
using Coo.Domain.CareLog.Kinds.Bath;
using Coo.Domain.CareLog.Kinds.Diaper;
using Coo.Domain.CareLog.Kinds.Feeding;
using Coo.Domain.CareLog.Kinds.Health;
using Coo.Domain.CareLog.Kinds.Sleep;
using Coo.Domain.Common;
using Coo.Domain.Common.Versioning;
using Coo.Domain.Insights;
using Coo.Mobile.Application.CareLog;
using Coo.Mobile.Application.Notifications;
using Coo.Mobile.Application.Preferences;
using FluentAssertions;
using Xunit;

namespace Coo.Mobile.Application.Tests;

public sealed class ReminderPlannerTests
{
    private static readonly HouseholdId Household = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000a1"));
    private static readonly BabyId Baby = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000b1"));
    private static readonly DeviceId Device = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000d1"));
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");

    // Friday 23 October 2026, 14:00 in Amsterdam.
    private static readonly DateTimeOffset Now = new(2026, 10, 23, 14, 0, 0, TimeSpan.FromHours(2));
    private long _wall = 1;

    [Fact]
    public void Plan_FeedEveryThreeHours_RemindsThreeHoursAfterTheLastFeedStarted()
    {
        // Arrange
        var feed = Entry(Bottle(), EntryTiming.Point(Now.AddHours(-1)));
        var settings = ReminderSettings.Off with { FeedEvery = TimeSpan.FromHours(3) };

        // Act
        var planned = ReminderPlanner.Plan(Today(lastFeed: feed), null, settings, QuietHours.Default, Zone, Now);

        // Assert
        var reminder = planned.Should().ContainSingle().Subject;
        reminder.Should().Match<PlannedReminder>(r => r.Id == "feed" && r.At == Now.AddHours(2) && r.Since == Now.AddHours(-1));
    }

    [Fact]
    public void Plan_FeedDueDuringQuietHours_IsLeftOutUnlessAlsoAtNight()
    {
        // Arrange: fed at 21:00, so three hours later is midnight.
        var evening = new DateTimeOffset(2026, 10, 23, 21, 0, 0, TimeSpan.FromHours(2));
        var feed = Entry(Bottle(), EntryTiming.Point(evening));
        var settings = ReminderSettings.Off with { FeedEvery = TimeSpan.FromHours(3) };

        // Act
        var quiet = ReminderPlanner.Plan(Today(lastFeed: feed), null, settings, QuietHours.Default, Zone, evening.AddMinutes(5));
        var night = ReminderPlanner.Plan(Today(lastFeed: feed), null, settings with { FeedAtNight = true }, QuietHours.Default, Zone, evening.AddMinutes(5));

        // Assert
        quiet.Should().BeEmpty();
        night.Should().ContainSingle().Which.At.Should().Be(evening.AddHours(3));
    }

    [Fact]
    public void Plan_FeedRunning_NoFeedReminderButATimerReminder()
    {
        // Arrange: a breastfeed running for 10 minutes.
        var running = Entry(BreastFeed.Start(BreastSide.Left, Now.AddMinutes(-10)), null);
        var settings = new ReminderSettings(TimeSpan.FromHours(3), false, true, false);

        // Act
        var planned = ReminderPlanner.Plan(Today(running: [running], lastFeed: running), null, settings, QuietHours.Default, Zone, Now);

        // Assert
        var timer = planned.Should().ContainSingle().Subject;
        timer.Kind.Should().Be(ReminderKind.Timer);
        timer.Id.Should().Be($"timer:{running.Id.Value}");
        timer.At.Should().Be(Now.AddMinutes(35));
    }

    [Fact]
    public void Plan_NapWindow_TheChosenLeadBeforeThePredictedWindowOpens()
    {
        // Arrange: awake since 13:30, the window predicted to open at 15:00, reminded ten minutes before.
        var settings = ReminderSettings.Off with { NapWindow = true, NapLeadMinutes = 10 };
        var sleep = Window(Now.AddMinutes(-30), Now.AddMinutes(60));

        // Act
        var planned = ReminderPlanner.Plan(Today(awakeSince: Now.AddMinutes(-30)), sleep, settings, QuietHours.Default, Zone, Now);

        // Assert
        planned.Should().ContainSingle().Which.Should().Match<PlannedReminder>(
            r => r.Kind == ReminderKind.Nap && r.At == Now.AddMinutes(50) && r.Opens == Now.AddMinutes(60));
    }

    [Fact]
    public void Plan_PredictedBedtime_IsABedtimeReminder()
    {
        // Arrange
        var settings = ReminderSettings.Off with { NapWindow = true };
        var sleep = Window(Now.AddMinutes(-30), Now.AddMinutes(60), bedtime: true);

        // Act
        var planned = ReminderPlanner.Plan(Today(awakeSince: Now.AddMinutes(-30)), sleep, settings, QuietHours.Default, Zone, Now);

        // Assert
        planned.Should().ContainSingle().Which.Kind.Should().Be(ReminderKind.Bedtime);
    }

    [Fact]
    public void Plan_NapWindowOnWithoutAPrediction_PlansNothing()
    {
        // Arrange: no prediction (none yet, or no Premium)
        var settings = ReminderSettings.Off with { NapWindow = true };

        // Act
        var planned = ReminderPlanner.Plan(Today(awakeSince: Now.AddMinutes(-30)), null, settings, QuietHours.Default, Zone, Now);

        // Assert
        planned.Should().BeEmpty();
    }

    private static SleepPrediction Window(DateTimeOffset awake, DateTimeOffset opens, bool bedtime = false) => new(
        1, bedtime, awake, opens, opens.AddMinutes(15), opens.AddMinutes(30), PredictionConfidence.High, opens.AddMinutes(15) - awake,
        null, 0, 0, WakeWindowPrior.For(64), false, SleepPredictor.Version);

    [Fact]
    public void Plan_ReminderTimeAlreadyPassed_PlansNothing()
    {
        // Arrange: fed four hours ago with a three-hour reminder; asleep, so no nap reminder either.
        var feed = Entry(Bottle(), EntryTiming.Point(Now.AddHours(-4)));
        var sleep = Entry(new SleepDetails(), EntryTiming.Session(TimeRange.Open(Now.AddMinutes(-20))));
        var settings = new ReminderSettings(TimeSpan.FromHours(3), true, true, true);

        // Act
        var planned = ReminderPlanner.Plan(Today(running: [sleep], lastFeed: feed, awakeSince: Now.AddHours(-2)), Window(Now.AddHours(-2), Now.AddHours(1)), settings, QuietHours.Default, Zone, Now);

        // Assert
        planned.Should().BeEmpty();
    }

    [Fact]
    public void Plan_AllOff_PlansNothing()
    {
        // Arrange
        var feed = Entry(Bottle(), EntryTiming.Point(Now.AddHours(-1)));

        // Act
        var planned = ReminderPlanner.Plan(Today(lastFeed: feed, awakeSince: Now), null, ReminderSettings.Off, QuietHours.Default, Zone, Now);

        // Assert
        planned.Should().BeEmpty();
    }

    [Fact]
    public void Plan_DiaperEveryThreeHours_RemindsAfterTheLastChange()
    {
        // Arrange: changed at 13:00.
        var diaper = Entry(new DiaperDetails(DiaperContents.Wet), EntryTiming.Point(Now.AddHours(-1)));
        var settings = ReminderSettings.Off with { DiaperEvery = TimeSpan.FromHours(3) };

        // Act
        var planned = ReminderPlanner.Plan(Today(lastDiaper: diaper), null, settings, QuietHours.Default, Zone, Now);

        // Assert
        planned.Should().ContainSingle().Which.Should().Match<PlannedReminder>(r =>
            r.Kind == ReminderKind.Diaper && r.At == Now.AddHours(2) && r.Since == Now.AddHours(-1));
    }

    [Fact]
    public void Plan_DiaperDueAtNight_IsLeftOutUnlessAlsoAtNight()
    {
        // Arrange: changed at 22:00, so three hours later is 01:00.
        var evening = new DateTimeOffset(2026, 10, 23, 22, 0, 0, TimeSpan.FromHours(2));
        var diaper = Entry(new DiaperDetails(DiaperContents.Wet), EntryTiming.Point(evening));
        var settings = ReminderSettings.Off with { DiaperEvery = TimeSpan.FromHours(3) };

        // Act
        var quiet = ReminderPlanner.Plan(Today(lastDiaper: diaper), null, settings, QuietHours.Default, Zone, evening);
        var night = ReminderPlanner.Plan(Today(lastDiaper: diaper), null, settings with { DiaperAtNight = true }, QuietHours.Default, Zone, evening);

        // Assert
        quiet.Should().BeEmpty();
        night.Should().ContainSingle().Which.At.Should().Be(evening.AddHours(3));
    }

    [Fact]
    public void Plan_BathEveryOtherDay_TwoDaysAfterTheLastBathAtBathTime()
    {
        // Arrange: bathed yesterday at 19:30; every other day at 18:30.
        var bath = Entry(new BathDetails(), EntryTiming.Point(new DateTimeOffset(2026, 10, 22, 19, 30, 0, TimeSpan.FromHours(2))));
        var settings = ReminderSettings.Off with { BathEveryDays = 2, BathAt = new TimeOnly(18, 30) };

        // Act
        var planned = ReminderPlanner.Plan(Today(lastBath: bath), null, settings, QuietHours.Default, Zone, Now);

        // Assert
        planned.Should().ContainSingle().Which.At.Should().Be(new DateTimeOffset(2026, 10, 24, 18, 30, 0, TimeSpan.FromHours(2)));
    }

    [Fact]
    public void Plan_BathOverdueAndTimePassed_Tomorrow()
    {
        // Arrange: never bathed in the log, daily at 19:00, and it is 20:00.
        var evening = new DateTimeOffset(2026, 10, 23, 20, 0, 0, TimeSpan.FromHours(2));
        var settings = ReminderSettings.Off with { BathEveryDays = 1 };

        // Act
        var planned = ReminderPlanner.Plan(Today(), null, settings, QuietHours.Default, Zone, evening);

        // Assert
        planned.Should().ContainSingle().Which.At.Should().Be(new DateTimeOffset(2026, 10, 24, 19, 0, 0, TimeSpan.FromHours(2)));
    }

    [Fact]
    public void Plan_MedicineThreeTimesADay_EveryDoseInTheNextDay()
    {
        // Arrange: 08:00, 14:30 and 20:00; it is 14:00.
        var antibiotic = new MedicineReminder("Amoxicillin", "5 ml", [new TimeOnly(8, 0), new TimeOnly(14, 30), new TimeOnly(20, 0)]);
        var settings = ReminderSettings.Off with { Medicines = [antibiotic] };

        // Act
        var planned = ReminderPlanner.Plan(Today(), null, settings, QuietHours.Default, Zone, Now);

        // Assert
        planned.Select(p => p.At).Should().Equal(
            Now.AddMinutes(30), Now.AddHours(6), new DateTimeOffset(2026, 10, 24, 8, 0, 0, TimeSpan.FromHours(2)));
        planned.Should().OnlyContain(p => p.Kind == ReminderKind.Medicine && p.Medicine == antibiotic);
    }

    [Fact]
    public void Plan_VitaminAlreadyGiven_SkipsThatDose()
    {
        // Arrange: vitamin D at 15:00; D3 drops logged at 13:30, within three hours before it.
        var given = Entry(MedicineDetails.Create("D3 drops", null).Value, EntryTiming.Point(Now.AddMinutes(-30)));
        var settings = ReminderSettings.Off with { Medicines = [new MedicineReminder("Vitamin D", null, [new TimeOnly(15, 0)])] };

        // Act
        var planned = ReminderPlanner.Plan(Today(medicines: [given]), null, settings, QuietHours.Default, Zone, Now);

        // Assert: today's dose is skipped, tomorrow's is not reached within a day.
        planned.Should().BeEmpty();
    }

    [Fact]
    public void Plan_MedicineCourseEndsToday_NothingTomorrow()
    {
        // Arrange: the course's last day is today, one dose at 20:00.
        var course = new MedicineReminder("Ibuprofen", null, [new TimeOnly(20, 0)], new DateOnly(2026, 10, 23));
        var settings = ReminderSettings.Off with { Medicines = [course] };

        // Act
        var tonight = ReminderPlanner.Plan(Today(), null, settings, QuietHours.Default, Zone, Now);
        var later = ReminderPlanner.Plan(Today(), null, settings, QuietHours.Default, Zone, Now.AddHours(7));

        // Assert
        tonight.Should().ContainSingle().Which.At.Should().Be(Now.AddHours(6));
        later.Should().BeEmpty();
    }

    [Theory]
    [InlineData(-181, true)] // Nobody has fed since.
    [InlineData(-10, false)] // The other parent fed ten minutes ago.
    public void StillDue_Feed_UntilANewerFeedIsLogged(int fedMinutes, bool expected)
    {
        // Arrange
        var today = Today(lastFeed: Entry(Bottle(), EntryTiming.Point(Now.AddMinutes(fedMinutes))));
        var settings = ReminderSettings.Off with { FeedEvery = TimeSpan.FromHours(3) };

        // Act
        var due = ReminderPlanner.StillDue("feed", Now.AddMinutes(-1), today, settings, Zone, Now);

        // Assert
        due.Should().Be(expected);
    }

    [Fact]
    public void StillDue_FeedRunning_IsAnswered()
    {
        // Arrange
        var feed = Entry(BreastFeed.Start(BreastSide.Left, Now.AddMinutes(-2)), null);
        var settings = ReminderSettings.Off with { FeedEvery = TimeSpan.FromHours(3) };

        // Act
        var due = ReminderPlanner.StillDue("feed", Now.AddMinutes(-5), Today([feed], lastFeed: feed), settings, Zone, Now);

        // Assert
        due.Should().BeFalse();
    }

    [Fact]
    public void StillDue_Timer_OnlyWhileThatTimerRuns()
    {
        // Arrange
        var feed = Entry(BreastFeed.Start(BreastSide.Left, Now.AddMinutes(-50)), null);
        var settings = ReminderSettings.Off with { TimerRunning = true };
        var id = $"timer:{feed.Id.Value}";

        // Act
        var running = ReminderPlanner.StillDue(id, Now.AddMinutes(-5), Today([feed]), settings, Zone, Now);
        var stopped = ReminderPlanner.StillDue(id, Now.AddMinutes(-5), Today(), settings, Zone, Now);

        // Assert
        (running, stopped).Should().Be((true, false));
    }

    [Fact]
    public void StillDue_Nap_UntilAsleepSleptOrLongPast()
    {
        // Arrange: reminded half an hour ago, awake for two hours.
        var settings = ReminderSettings.Off with { NapWindow = true };
        var at = Now.AddMinutes(-30);
        var asleep = Entry(new SleepDetails(), EntryTiming.Session(TimeRange.Open(Now.AddMinutes(-3))));
        bool Due(TodaySummary today, DateTimeOffset now) => ReminderPlanner.StillDue("nap", at, today, settings, Zone, now);

        // Act and assert
        Due(Today(awakeSince: Now.AddHours(-2)), Now).Should().BeTrue();
        Due(Today([asleep], awakeSince: Now.AddHours(-2)), Now).Should().BeFalse();
        Due(Today(awakeSince: Now.AddMinutes(-5)), Now).Should().BeFalse();
        Due(Today(awakeSince: Now.AddHours(-2)), Now.AddHours(3)).Should().BeFalse();
    }

    [Fact]
    public void StillDue_DiaperBathAndMedicine_UntilLoggedAfterwards()
    {
        // Arrange: a dose at 13:30, a bath at 13:00, a diaper check at 13:00 (three hours after 10:00).
        var settings = ReminderSettings.Off with
        {
            DiaperEvery = TimeSpan.FromHours(3),
            BathEveryDays = 1,
            Medicines = [new MedicineReminder("Vitamin D", null, [new TimeOnly(13, 30)])],
        };
        var slot = Now.AddMinutes(-30);
        var dose = $"med:0:{slot.ToUnixTimeSeconds()}";
        var before = Today(
            lastDiaper: Entry(new DiaperDetails(DiaperContents.Wet), EntryTiming.Point(Now.AddHours(-4))),
            lastBath: Entry(new BathDetails(), EntryTiming.Point(Now.AddDays(-1))),
            medicines: [Entry(MedicineDetails.Create("Vitamin D", null).Value, EntryTiming.Point(slot.AddDays(-1)))]);
        var after = Today(
            lastDiaper: Entry(new DiaperDetails(DiaperContents.Wet), EntryTiming.Point(Now.AddMinutes(-2))),
            lastBath: Entry(new BathDetails(), EntryTiming.Point(Now.AddMinutes(-2))),
            medicines: [Entry(MedicineDetails.Create("Vitamin D", null).Value, EntryTiming.Point(Now.AddMinutes(-2)))]);
        bool[] Due(TodaySummary today) =>
        [
            ReminderPlanner.StillDue("diaper", Now.AddHours(-1), today, settings, Zone, Now),
            ReminderPlanner.StillDue("bath", Now.AddHours(-1), today, settings, Zone, Now),
            ReminderPlanner.StillDue(dose, slot, today, settings, Zone, Now),
        ];

        // Act and assert
        Due(before).Should().OnlyContain(d => d);
        Due(after).Should().OnlyContain(d => !d);
    }

    [Fact]
    public void StillDue_ReminderTurnedOff_IsAnswered()
    {
        // Arrange
        var today = Today(lastFeed: Entry(Bottle(), EntryTiming.Point(Now.AddHours(-5))));
        List<string> ids = ["feed", "timer:x", "nap", "diaper", "bath", "med:0:1"];

        // Act
        var due = ids
            .Where(id => ReminderPlanner.StillDue(id, Now, today, ReminderSettings.Off, Zone, Now));

        // Assert
        due.Should().BeEmpty();
    }

    private static BottleFeed Bottle() => BottleFeed.Of(Milk.Formula, Volume.FromMillilitres(120).Value).Value;

    private static TodaySummary Today(
        IReadOnlyList<CareEntry>? running = null, CareEntry? lastFeed = null, DateTimeOffset? awakeSince = null, CareEntry? lastDiaper = null,
        CareEntry? lastBath = null, IReadOnlyList<CareEntry>? medicines = null) =>
        new(running ?? [], lastFeed, lastDiaper, null, null, awakeSince, [], DayMath.Day(DayMath.DateOf(Now, Zone), Zone),
            LastBath: lastBath, Medicines: medicines);

    private CareEntry Entry(EntryDetails details, EntryTiming? timing) =>
        CareEntry.Create(
            new EntryId(Guid.CreateVersion7(Now.AddMilliseconds(++_wall))), Household, EntrySubject.Baby(Baby), details, timing,
            PersonRef.ThisDevicesPerson, EntrySource.Manual, new HlcStamp(++_wall, 0, Device), Now).Value;
}
