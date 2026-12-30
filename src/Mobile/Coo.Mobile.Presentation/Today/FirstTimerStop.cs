namespace Coo.Mobile.Presentation.Today;

/// <summary>
/// When Today may ask for the notification permission that a running timer's lock-screen buttons need (Android 13+): once
/// a timer has stopped and nothing else runs. Asking at the start covered the timer while the parent was already feeding.
/// </summary>
public sealed class FirstTimerStop
{
    private bool _ran;

    /// <summary>
    /// After an action on Today: how many timers ran before and after it. <paramref name="moreToCome"/> is the awake
    /// check, which ends a sleep and then starts what was tapped: the question must not land on that.
    /// </summary>
    public bool ShouldAsk(int before, int after, bool succeeded, bool moreToCome)
    {
        _ran |= before > 0 || after > 0;
        if (!succeeded || moreToCome || !_ran || after > 0)
            return false;
        _ran = false;
        return true;
    }
}
