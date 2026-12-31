using Coo.Domain.Common;
using Coo.Mobile.Application.Auth;
using Coo.Mobile.Application.Billing;
using Coo.Mobile.Application.Households;
using Coo.Mobile.Application.Preferences;
using NSubstitute;

namespace Coo.Mobile.Application.Tests;

/// <summary>The one Premium card: after a week, on a logging day, by day, for one day, and never after "Not now".</summary>
public sealed class PremiumCardTests
{
    private static readonly DateTimeOffset Start = new(2026, 10, 1, 12, 0, 0, TimeSpan.FromHours(2));
    private static readonly DateTimeOffset AfterAWeek = Start.AddDays(7).AddHours(1);
    private static readonly HouseholdId Household = new(Guid.Parse("7a1c0000-0000-7000-8000-0000000000a1"));

    private readonly IBillingService _billing = Substitute.For<IBillingService>();
    private readonly IDevicePreferences _preferences = Substitute.For<IDevicePreferences>();
    private PremiumCardState _state = PremiumCardState.None;

    public PremiumCardTests()
    {
        _preferences.GetPremiumCardAsync(Arg.Any<CancellationToken>()).Returns(_ => _state);
        _preferences.When(p => p.SetPremiumCardAsync(Arg.Any<PremiumCardState>(), Arg.Any<CancellationToken>())).Do(c => _state = c.Arg<PremiumCardState>());
        _preferences.GetAppearanceAsync(Arg.Any<CancellationToken>()).Returns(AppearancePreferences.Default);
    }

    [Fact]
    public async Task ShouldShow_FirstDays_WaitsAWeek()
    {
        // Act
        var first = await ShowAsync(Start);
        var sixth = await ShowAsync(Start.AddDays(6));
        var eighth = await ShowAsync(AfterAWeek);

        // Assert
        (first, sixth, eighth).Should().Be((false, false, true));
    }

    [Fact]
    public async Task ShouldShow_ShownOnce_StaysThatDayAndNeverReturns()
    {
        // Arrange
        await ShowAsync(Start);
        await ShowAsync(AfterAWeek);

        // Act
        var sameDay = await ShowAsync(AfterAWeek.AddHours(3));
        var nextDay = await ShowAsync(AfterAWeek.AddDays(1));

        // Assert
        (sameDay, nextDay).Should().Be((true, false));
    }

    [Fact]
    public async Task ShouldShow_NotNow_NeverReturns()
    {
        // Arrange
        await ShowAsync(Start);
        await ShowAsync(AfterAWeek);

        // Act
        await Card().CloseAsync(CancellationToken.None);

        // Assert
        (await ShowAsync(AfterAWeek.AddMinutes(1))).Should().BeFalse();
    }

    [Theory]
    [InlineData(10, 5, false, false)] // At night (23:00), inside quiet hours.
    [InlineData(0, 2, false, false)] // A day with hardly anything logged.
    [InlineData(0, 5, true, false)] // A feed or a sleep runs.
    [InlineData(0, 5, false, true)]
    public async Task ShouldShow_OnlyAtACalmMoment(int hoursLater, int entries, bool timerRuns, bool expected)
    {
        // Arrange
        await ShowAsync(Start);

        // Act
        var shows = await ShowAsync(AfterAWeek.AddHours(hoursLater), entries, timerRuns);

        // Assert
        shows.Should().Be(expected);
        _state.Shown.HasValue.Should().Be(expected);
    }

    [Fact]
    public async Task ShouldShow_WithPremium_Never()
    {
        // Arrange
        await ShowAsync(Start);
        _billing.IsPremiumCached.Returns(true);

        // Act and Assert
        (await ShowAsync(AfterAWeek)).Should().BeFalse();
    }

    [Fact]
    public async Task HasTrial_PlaySilent_IsNoAndAsksAgain()
    {
        // Arrange
        IReadOnlyList<PremiumOffer> none = [], yearly = [new(PremiumPlan.Yearly, "€29.99", 29_990_000, true)];
        _billing.GetOffersAsync(Arg.Any<CancellationToken>()).Returns(none, yearly);
        var invite = new PremiumInvite(_billing);

        // Act
        var offline = await invite.HasTrialAsync();
        var online = await invite.HasTrialAsync();
        await invite.HasTrialAsync();

        // Assert
        (offline, online).Should().Be((false, true));
        await _billing.Received(2).GetOffersAsync(Arg.Any<CancellationToken>());
    }

    private PremiumCard Card() => new(_billing, _preferences, new Account(Substitute.For<ISessionStore>()), Substitute.For<IFamilyStore>());

    private Task<bool> ShowAsync(DateTimeOffset now, int entries = 5, bool timerRuns = false) =>
        Card().ShouldShowAsync(Household, now, entries, timerRuns, CancellationToken.None);
}
