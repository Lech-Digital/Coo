using Coo.Mobile.Presentation.Today;

namespace Coo.Mobile.Presentation.Tests;

public sealed class FirstTimerStopTests
{
    [Fact]
    public void Starting_a_timer_never_asks_and_stopping_it_does()
    {
        var moment = new FirstTimerStop();
        Assert.False(moment.ShouldAsk(before: 0, after: 1, succeeded: true, moreToCome: false));
        Assert.False(moment.ShouldAsk(before: 1, after: 1, succeeded: true, moreToCome: false)); // switched side
        Assert.True(moment.ShouldAsk(before: 1, after: 0, succeeded: true, moreToCome: false));
    }

    [Fact]
    public void A_log_without_a_timer_does_not_ask() =>
        Assert.False(new FirstTimerStop().ShouldAsk(before: 0, after: 0, succeeded: true, moreToCome: false));

    [Fact]
    public void A_timer_started_before_the_app_was_reopened_counts() =>
        Assert.True(new FirstTimerStop().ShouldAsk(before: 1, after: 0, succeeded: true, moreToCome: false));

    [Fact]
    public void Another_timer_still_running_or_a_failure_waits()
    {
        var moment = new FirstTimerStop();
        Assert.False(moment.ShouldAsk(before: 2, after: 1, succeeded: true, moreToCome: false));
        Assert.False(moment.ShouldAsk(before: 1, after: 0, succeeded: false, moreToCome: false));
        Assert.True(moment.ShouldAsk(before: 0, after: 0, succeeded: true, moreToCome: false));
    }

    [Fact]
    public void Waking_the_baby_to_feed_does_not_ask_over_the_feed()
    {
        var moment = new FirstTimerStop();
        Assert.False(moment.ShouldAsk(before: 1, after: 0, succeeded: true, moreToCome: true));
        Assert.False(moment.ShouldAsk(before: 0, after: 1, succeeded: true, moreToCome: false));
        Assert.True(moment.ShouldAsk(before: 1, after: 0, succeeded: true, moreToCome: false));
    }
}
