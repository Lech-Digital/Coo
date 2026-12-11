using Coo.Domain.Households;
using Coo.Mobile.Application.Insights;
using Coo.Mobile.Application.Preferences;
using Coo.Mobile.Presentation.Formatting;
using Coo.Mobile.Presentation.Localization;
using Coo.Mobile.Presentation.Log;

namespace Coo.Mobile.Presentation.Tests;

/// <summary>The sleep pattern in one sentence.</summary>
[Collection(nameof(StringsState))]
public sealed class SleepPatternTextTests : IDisposable
{
    private static readonly Formats Clock24 = new(true, VolumeUnit.Millilitres);

    public SleepPatternTextTests() => Strings.Use(new LanguagePreference("en"), null);

    public void Dispose() => Strings.Use(LanguagePreference.System, null);

    [Fact]
    public void Describe_UsualLongestSleep_SaysWhenItStartsAndHowLong()
    {
        // Arrange
        var pattern = new SleepPattern([], new TimeOnly(19, 10), TimeSpan.FromMinutes(340));

        // Act
        var text = SleepPatternViewModel.Describe(pattern, "Lena", Clock24);

        // Assert
        text.Should().Be("Lena’s longest sleep usually starts around 19:10 and lasts about 5 h 40 m.");
    }

    [Fact]
    public void Describe_TooFewDays_SaysHowManyAreNeeded()
    {
        // Arrange
        var pattern = new SleepPattern([], null, null);

        // Act
        var text = SleepPatternViewModel.Describe(pattern, "Lena", Clock24);

        // Assert
        text.Should().Contain("3 days");
    }

    [Theory]
    [InlineData(0.0, 2026, 12, 1, 12, 0)]
    [InlineData(0.25, 2026, 12, 1, 18, 0)]
    [InlineData(0.5, 2026, 12, 2, 0, 0)]
    [InlineData(0.6, 2026, 12, 2, 2, 24)]
    [InlineData(1.0, 2026, 12, 2, 11, 59)]
    public void MomentAt_FractionDownTheColumn_FallsOnTheEveningOrTheMorningAfter(double fraction, int year, int month, int day, int hour, int minute)
    {
        // Act: a column runs from noon on its evening to noon the next day.
        var (date, time) = SleepPatternViewModel.MomentAt(new DateOnly(2026, 12, 1), fraction);

        // Assert
        date.Should().Be(new DateOnly(year, month, day));
        time.Should().Be(new TimeOnly(hour, minute));
    }
}
