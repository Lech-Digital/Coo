using Coo.Domain.Common;

namespace Coo.Domain.CareLog.Kinds.Sleep;

/// <summary>Why two sleeps cannot become one (Spec 020 §4), in the order the rules are checked.</summary>
public enum SleepMergeRefusal
{
    /// <summary>Not two sleeps of one baby.</summary>
    DifferentBaby,

    /// <summary>One is read-only (quarantined, rejected) or already deleted.</summary>
    ReadOnly,

    /// <summary>The earlier sleep still runs.</summary>
    Running,

    /// <summary>The two overlap in time.</summary>
    Overlap,

    /// <summary>The baby was awake longer than <see cref="SleepThresholds.MergeGapAtMost"/> between them.</summary>
    NotClose,

    /// <summary>One sleep would run longer than <see cref="SleepThresholds.MaxDuration"/>, or hold too many wakes.</summary>
    TooLong,

    /// <summary>The joined notes would pass the note length limit.</summary>
    NoteTooLong,
}

/// <summary>
/// What merging does: the earlier sleep (<see cref="SurvivorId"/>) takes <see cref="Details"/>, <see cref="Timing"/> and
/// <see cref="Note"/>, and the later one (<see cref="DeletedId"/>) is deleted.
/// </summary>
public sealed record SleepMergePlan(EntryId SurvivorId, SleepDetails Details, EntryTiming Timing, Note? Note, EntryId DeletedId);

/// <summary>A merge plan, or the reason there is none. Exactly one of the two is set.</summary>
public sealed record SleepMergeOutcome(SleepMergePlan? Plan, SleepMergeRefusal? Refusal)
{
    public bool IsMergeable => Plan is not null;
}

/// <summary>
/// One sleep with a short wake in it, instead of two sleeps (Spec 020): "Sleeps again" right after "Woke up", and merging
/// two sleeps logged apart. The time awake is kept as a <see cref="SleepWake"/>, so it is never counted as sleep, and the
/// session still runs from the first start to the last end.
/// </summary>
public static class SleepMerge
{
    public const string NoteSeparator = " · ";

    /// <summary>Whether "Sleeps again" applies to <paramref name="sleep"/> at <paramref name="now"/>: it ended, and not long ago.</summary>
    public static bool CanSleepAgain(CareEntry sleep, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(sleep);
        return !sleep.IsDeleted && sleep is { Details: SleepDetails, Timing: SessionTiming { Range.End: { } woke } }
            && now >= woke - TimeSpan.FromMinutes(1) && now - woke <= SleepThresholds.SleepsAgainWindow;
    }

    /// <summary>
    /// "Sleeps again": the ended sleep runs on from now, and the time since it ended becomes a wake. A wake shorter than
    /// <see cref="SleepThresholds.ShortestWake"/> was a mistaken "Woke up", and the sleep simply runs on without one.
    /// </summary>
    public static Result<(SleepDetails Details, EntryTiming Timing)> SleepAgain(CareEntry sleep, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(sleep);
        if (!CanSleepAgain(sleep, now))
            return Result<(SleepDetails, EntryTiming)>.Failure(SleepErrors.NotJustWoken);

        var details = (SleepDetails)sleep.Details;
        var range = ((SessionTiming)sleep.Timing).Range;
        var woke = range.End!.Value;
        var open = TimeRange.Open(range.Start);
        var kept = details.FittedTo(range, now);
        var next = now - woke >= SleepThresholds.ShortestWake
            ? kept.WithWakes([.. kept.Wakes, new SleepWake(woke, now)])
            : Result<SleepDetails>.Ok(kept);
        return next.IsFailure
            ? Result<(SleepDetails, EntryTiming)>.Failure(next.Error!)
            : Result<(SleepDetails, EntryTiming)>.Ok((next.Value, EntryTiming.Session(open)));
    }

    /// <summary>The sleep just before <paramref name="sleep"/> that it may merge with, if any, from <paramref name="candidates"/>.</summary>
    public static CareEntry? Previous(CareEntry sleep, IEnumerable<CareEntry> candidates, DateTimeOffset now) =>
        candidates
            .Where(c => c.Id != sleep.Id && c.Timing.OccurredAt < sleep.Timing.OccurredAt && Plan(c, sleep, now: now).IsMergeable)
            .MaxBy(c => c.Timing.OccurredAt);

    /// <summary>The sleep just after <paramref name="sleep"/> that it may merge with, if any.</summary>
    public static CareEntry? Next(CareEntry sleep, IEnumerable<CareEntry> candidates, DateTimeOffset now) =>
        candidates
            .Where(c => c.Id != sleep.Id && c.Timing.OccurredAt > sleep.Timing.OccurredAt && Plan(sleep, c, now: now).IsMergeable)
            .MinBy(c => c.Timing.OccurredAt);

    /// <summary>
    /// Plans merging two sleeps of one baby, in either order. The earlier must have ended; the later may still run (then the
    /// merged sleep runs too). <paramref name="isReadOnly"/> tells which entries this device must not change.
    /// </summary>
    public static SleepMergeOutcome Plan(CareEntry a, CareEntry b, Func<CareEntry, bool>? isReadOnly = null, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Id == b.Id)
            throw new ArgumentException("A sleep cannot be merged with itself.", nameof(b));

        if (a is not { Details: SleepDetails, Timing: SessionTiming, Subject: BabySubject sa }
            || b is not { Details: SleepDetails, Timing: SessionTiming, Subject: BabySubject sb } || sa.BabyId != sb.BabyId)
            return Refuse(SleepMergeRefusal.DifferentBaby);
        if (a.IsDeleted || b.IsDeleted || isReadOnly?.Invoke(a) == true || isReadOnly?.Invoke(b) == true)
            return Refuse(SleepMergeRefusal.ReadOnly);

        // Equal starts: the lowest id is the earlier, so every phone plans the same merge.
        var (earlier, later) = a.Timing.OccurredAt < b.Timing.OccurredAt || (a.Timing.OccurredAt == b.Timing.OccurredAt && a.Id.Value.CompareTo(b.Id.Value) < 0)
            ? (a, b) : (b, a);
        var first = ((SessionTiming)earlier.Timing).Range;
        var second = ((SessionTiming)later.Timing).Range;
        if (first.End is not { } woke)
            return Refuse(SleepMergeRefusal.Running);
        if (second.Start < woke)
            return Refuse(SleepMergeRefusal.Overlap);
        if (second.Start - woke > SleepThresholds.MergeGapAtMost)
            return Refuse(SleepMergeRefusal.NotClose);
        if (second.End is { } end && end - first.Start > SleepThresholds.MaxDuration)
            return Refuse(SleepMergeRefusal.TooLong);

        var at = now ?? second.End ?? second.Start;
        var one = (SleepDetails)earlier.Details;
        var two = (SleepDetails)later.Details;
        List<SleepWake> wakes = [.. SleepTime.WakesWithin(one, first, at)];
        if (second.Start - woke >= SleepThresholds.ShortestWake)
            wakes.Add(new SleepWake(woke, second.Start));
        wakes.AddRange(SleepTime.WakesWithin(two, second, at));

        var details = new SleepDetails(one.KindOverride ?? two.KindOverride).WithWakes(wakes);
        if (details.IsFailure)
            return Refuse(SleepMergeRefusal.TooLong);

        var range = TimeRange.Create(first.Start, second.End);
        if (range.IsFailure)
            return Refuse(SleepMergeRefusal.Overlap);

        var note = Note.From(string.Join(NoteSeparator, new[] { earlier.Note?.Text, later.Note?.Text }.Where(t => !string.IsNullOrEmpty(t))));
        if (note.IsFailure)
            return Refuse(SleepMergeRefusal.NoteTooLong);

        return new SleepMergeOutcome(new SleepMergePlan(earlier.Id, details.Value, EntryTiming.Session(range.Value), note.Value, later.Id), null);
    }

    private static SleepMergeOutcome Refuse(SleepMergeRefusal refusal) => new(null, refusal);
}
