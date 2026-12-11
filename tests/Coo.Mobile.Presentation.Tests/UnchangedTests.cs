using Coo.Mobile.Application.Insights;
using Coo.Mobile.Presentation.Log;

namespace Coo.Mobile.Presentation.Tests;

/// <summary>A refresh that brings the same thing again keeps what is shown, so the page does not redraw.</summary>
public sealed class UnchangedTests
{
    [Fact]
    public void Keep_SameItemsInANewList_KeepsTheCurrentList()
    {
        // Arrange
        IReadOnlyList<CompareRow> current = [new("sleep", "Sleep", ["14 h", "13 h"])];
        IReadOnlyList<CompareRow> next = [new("sleep", "Sleep", ["14 h", "13 h"])];

        // Act
        var kept = Unchanged.Keep(current, next);

        // Assert
        kept.Should().BeSameAs(current);
    }

    [Fact]
    public void Keep_OneValueDiffers_TakesTheNewList()
    {
        // Arrange
        IReadOnlyList<CompareRow> current = [new("sleep", "Sleep", ["14 h", "13 h"])];
        IReadOnlyList<CompareRow> next = [new("sleep", "Sleep", ["14 h", "12 h"])];

        // Act
        var kept = Unchanged.Keep(current, next);

        // Assert
        kept.Should().BeSameAs(next);
    }

    [Fact]
    public void SleepPattern_SameDaysLoadedTwice_AreEqual()
    {
        // Arrange
        static SleepPattern Load() => new(
            [new PatternDay(new DateOnly(2026, 12, 1), [new PatternSleep(0.3, 0.6, true)], [0.2, 0.7], true, TimeSpan.FromHours(7), new TimeOnly(19, 0), [0.4])],
            new TimeOnly(19, 0),
            TimeSpan.FromHours(7));

        // Act
        var same = Load().Equals(Load());

        // Assert
        same.Should().BeTrue();
    }

    [Fact]
    public void SleepPattern_OneFeedMoved_IsNotEqual()
    {
        // Arrange
        static SleepPattern Load(double feed) => new(
            [new PatternDay(new DateOnly(2026, 12, 1), [new PatternSleep(0.3, 0.6, true)], [feed], true, TimeSpan.FromHours(7), new TimeOnly(19, 0))],
            new TimeOnly(19, 0),
            TimeSpan.FromHours(7));

        // Act
        var same = Load(0.2).Equals(Load(0.25));

        // Assert
        same.Should().BeFalse();
    }
}
