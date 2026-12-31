using Coo.Domain.CareLog;
using Coo.Domain.CareLog.Kinds.Sleep;
using Coo.Domain.Common;
using Coo.Domain.Common.Versioning;
using Coo.Domain.Households;
using Coo.Mobile.Application.CareLog;
using Coo.Mobile.Application.Notifications;
using Coo.Mobile.Application.Preferences;
using Coo.Mobile.Presentation.Formatting;
using Coo.Mobile.Presentation.Localization;
using Coo.Mobile.Presentation.Notifications;
using Coo.Mobile.Presentation.Theme;
using Coo.Mobile.Presentation.Today;
using NSubstitute;

namespace Coo.Mobile.Presentation.Tests;

/// <summary>Spec 020: a sleep's title names its wakes, and its clock skips them. "Sleeps again" is no longer offered (1.15.1).</summary>
[Collection(nameof(StringsState))]
public sealed class SleepWakeTextTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 14, 0, 0, TimeSpan.FromHours(2));
    private static readonly HouseholdId Household = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000a1"));
    private static readonly BabyId Baby = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000b1"));
    private static readonly DeviceId Device = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000d1"));
    private static readonly Formats Ml = new(true, VolumeUnit.Millilitres);

    private readonly ICareLogStore _store = Substitute.For<ICareLogStore>();
    private readonly IVersionClock _clock = Substitute.For<IVersionClock>();
    private long _wall = 10;

    public SleepWakeTextTests()
    {
        Strings.Use(new LanguagePreference("en"), null);
        _clock.NextAsync(Arg.Any<CancellationToken>()).Returns(_ => new HlcStamp(++_wall, 0, Device));
    }

    public void Dispose() => Strings.Use(LanguagePreference.System, null);

    [Fact]
    public void Title_NapWithAWake_IsTheTimeAsleepAndNamesTheWake()
    {
        // Arrange: 12:00–13:48 with a wake 13:00–13:08.
        var sleep = Sleep(Now.AddHours(-2), Now.AddMinutes(-12), (Now.AddHours(-1), Now.AddMinutes(-52)));

        // Act
        var title = Ml.Title(sleep, Now);

        // Assert
        title.Should().Be("Nap · 1 h 40 m · woke once for 8 m");
    }

    [Theory]
    [InlineData("pl", 1, "1 pobudka na 8")]
    [InlineData("pl", 2, "2 pobudki · razem 16")]
    [InlineData("pl", 5, "5 pobudek · razem 40")]
    [InlineData("de", 2, "2-mal wach · 16")]
    [InlineData("fr", 2, "2 réveils · 16")]
    [InlineData("es", 1, "1 despertar de 8")]
    [InlineData("it", 2, "2 risvegli · 16")]
    [InlineData("nl", 2, "2 keer wakker · samen 16")]
    public void Wakes_InEachLanguage_CountsThemWithThePluralForm(string language, int count, string expected)
    {
        // Arrange
        Strings.Use(new LanguagePreference(language), null);
        var wakes = Enumerable.Range(0, count).Select(i => (Now.AddHours(-5).AddMinutes(i * 30), Now.AddHours(-5).AddMinutes((i * 30) + 8))).ToArray();
        var sleep = Sleep(Now.AddHours(-6), Now.AddMinutes(-10), wakes);

        // Act
        var text = Formats.Wakes(sleep, Now);

        // Assert
        text.Should().StartWith(expected);
    }

    [Fact]
    public void Running_SleepWithAWake_CountsOnlyTheTimeAsleep()
    {
        // Arrange: asleep since 12:00, awake 13:00–13:10, asleep again since.
        var sleep = Sleep(Now.AddHours(-2), null, (Now.AddHours(-1), Now.AddMinutes(-50)));
        var section = new RunningSection(Actions());

        // Act
        section.Update(Snapshot(Summary(null, [sleep]), PaletteKind.Day, Now));

        // Assert
        var item = section.Items.Should().ContainSingle().Which;
        item.Digits.Should().Be(Formats.Clock(TimeSpan.FromMinutes(110)));
        item.Started.Should().Contain("woke once for 10");
    }

    [Fact]
    public void Notification_JustWoke_ShowsNothing_AndTheSleepClockSkipsTheWake()
    {
        // Arrange
        var woke = Sleep(Now.AddHours(-2), Now.AddMinutes(-10));
        var running = Sleep(Now.AddHours(-1), null, (Now.AddMinutes(-30), Now.AddMinutes(-20)));

        // Act
        var afterWaking = ReminderRefresher.Running(Summary(woke, []), Ml, TimeZoneInfo.Utc, Now);
        var asleep = ReminderRefresher.Running(Summary(null, [running]), Ml, TimeZoneInfo.Utc, Now);

        // Assert
        afterWaking.Should().BeEmpty();
        asleep.Should().ContainSingle().Which.Since.Should().Be(Now.AddMinutes(-50));
    }

    private HomeActions Actions()
    {
        var time = new FixedTime(Now);
        return new HomeActions(new LogEntry(_store, _clock, time), new ReviseEntry(_store, _clock, time), time)
        {
            Context = new HomeContext(Household, Baby),
        };
    }

    private static TodaySummary Summary(CareEntry? last, IReadOnlyList<CareEntry> running) =>
        new(running, null, null, last, null, last?.Timing is SessionTiming { Range.End: { } e } ? e : null, [],
            DayMath.Day(new DateOnly(2026, 10, 1), TimeZoneInfo.Utc));

    private static HomeSnapshot Snapshot(TodaySummary summary, PaletteKind palette, DateTimeOffset now)
    {
        var household = HouseholdSettings.Create(Household, VolumeUnit.Millilitres, "Europe/Amsterdam", new HlcStamp(1, 0, Device), []).Value;
        var baby = BabyProfile.Create(Baby, Household, "Zosia", [], new DateOnly(2026, 5, 1), null, new HlcStamp(1, 0, Device), new DateOnly(2026, 10, 1)).Value;
        return new HomeSnapshot(household, baby, summary, now, palette, Ml);
    }

    private CareEntry Sleep(DateTimeOffset start, DateTimeOffset? end, params (DateTimeOffset From, DateTimeOffset To)[] wakes) =>
        CareEntry.Create(new EntryId(Guid.CreateVersion7(start.AddTicks(++_wall))), Household, EntrySubject.Baby(Baby),
            new SleepDetails().WithWakes(wakes.Select(w => new SleepWake(w.From, w.To))).Value,
            EntryTiming.Session(TimeRange.Create(start, end).Value), PersonRef.ThisDevicesPerson, EntrySource.Timer, new HlcStamp(++_wall, 0, Device), Now).Value;

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();

        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("plus2", now.Offset, "plus2", "plus2");
    }
}
