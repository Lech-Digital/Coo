using Coo.Domain.CareLog;
using Coo.Domain.CareLog.Kinds.Development;
using Coo.Domain.CareLog.Kinds.Feeding;
using Coo.Domain.CareLog.Kinds.Pump;
using Coo.Domain.CareLog.Kinds.Sleep;

namespace Coo.Mobile.Application.CareLog;

/// <summary>
/// One timer of a kind at a time: a baby sleeps, feeds or has tummy time once, and a person pumps once. A second start is
/// refused on this phone (<see cref="ApplicationErrors.AlreadyRunning"/>); a second one that came by sync is shown once and
/// goes when the first ends.
/// </summary>
public static class RunningTimers
{
    /// <summary>A running breast feed, sleep, pumping session or tummy time. A sleep plan runs too, but it is not a timer.</summary>
    public static bool IsTimer(CareEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return !entry.IsDeleted && entry.Timing.IsInProgress && entry.Details is BreastFeed or SleepDetails or PumpDetails or TummyDetails;
    }

    /// <summary>The other running timers of the same kind for the same baby or person, as far back as Today looks.</summary>
    internal static async Task<IReadOnlyList<CareEntry>> SameAsAsync(ICareLogStore store, CareEntry entry, DateTimeOffset now, CancellationToken cancellationToken) =>
        [.. (await store.ListAsync(entry.HouseholdId, now - GetToday.LookBack, now.AddDays(1), cancellationToken))
            .OfType<LiveEntry>()
            .Select(l => l.Entry)
            .Where(e => e.Id != entry.Id && IsTimer(e) && e.Kind == entry.Kind && e.Subject == entry.Subject)];

    /// <summary>
    /// The same sleep or tummy time started again on another phone: later than <paramref name="ended"/>, before its end, and
    /// with nothing of its own (a note, a wake) to lose.
    /// </summary>
    internal static bool IsRepeatOf(CareEntry other, CareEntry ended) =>
        other.Details is TummyDetails or SleepDetails { Wakes.Count: 0 }
        && other.Note is null
        && ended.Timing is SessionTiming { Range: { End: { } end } range }
        && other.Timing.OccurredAt >= range.Start
        && other.Timing.OccurredAt < end;

    /// <summary>The running entries as Today shows them: a sleep or a tummy time that runs twice is one, the earlier.</summary>
    internal static IReadOnlyList<CareEntry> Shown(IEnumerable<CareEntry> entries)
    {
        var shown = new List<CareEntry>();
        foreach (var entry in entries.Where(e => e.Timing.IsInProgress).OrderBy(e => e.Timing.OccurredAt).ThenBy(e => e.Id.Value))
        {
            if (entry.Details is SleepDetails or TummyDetails && shown.Any(s => s.Kind == entry.Kind && s.Subject == entry.Subject))
                continue;
            shown.Add(entry);
        }

        return shown;
    }
}
