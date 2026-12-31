namespace Coo.Domain.CareLog.Kinds.Sleep;

/// <summary>A stretch of actual sleep inside a sleep session: between its start, its wakes and its end.</summary>
public readonly record struct SleepSegment(DateTimeOffset Start, DateTimeOffset End)
{
    public TimeSpan Length => End - Start;
}

/// <summary>
/// The time a sleep was actually asleep (Spec 020 §5): the session from its start to its end (or now, while it runs),
/// without its wakes. Every total, chart, report and prediction reads a sleep's length through here, never as end − start.
/// A wake outside the session (an older phone moved the end, ADR 0010 §3.2) is clipped to it, so the numbers never go
/// negative and never count a wake twice.
/// </summary>
public static class SleepTime
{
    /// <summary>The wakes inside the session, clipped to it, in order, without overlaps.</summary>
    public static IReadOnlyList<SleepWake> WakesWithin(SleepDetails details, TimeRange range, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(range);
        if (details.Wakes.Count == 0)
            return [];

        var end = range.End ?? (now > range.Start ? now : range.Start);
        var fitted = new List<SleepWake>(details.Wakes.Count);
        foreach (var wake in details.Wakes.OrderBy(w => w.Start))
        {
            var from = wake.Start > range.Start ? wake.Start : range.Start;
            var to = wake.End < end ? wake.End : end;
            if (fitted.Count > 0 && from < fitted[^1].End)
                from = fitted[^1].End;
            // A wake that ends the session (an old phone ended the sleep inside it) is not a wake: the baby is awake.
            if (to > from && to < end)
                fitted.Add(new SleepWake(from, to));
        }

        return fitted;
    }

    public static IReadOnlyList<SleepWake> WakesWithin(CareEntry entry, DateTimeOffset now) =>
        entry is { Details: SleepDetails details, Timing: SessionTiming session } ? WakesWithin(details, session.Range, now) : [];

    /// <summary>The stretches asleep, in order: one for a sleep without wakes.</summary>
    public static IReadOnlyList<SleepSegment> Segments(SleepDetails details, TimeRange range, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(range);
        var end = range.End ?? (now > range.Start ? now : range.Start);
        var segments = new List<SleepSegment>();
        var from = range.Start;
        foreach (var wake in WakesWithin(details, range, now))
        {
            if (wake.Start > from)
                segments.Add(new SleepSegment(from, wake.Start));
            from = wake.End;
        }

        if (end > from)
            segments.Add(new SleepSegment(from, end));
        return segments;
    }

    /// <summary>A sleep entry's stretches asleep; none for any other entry.</summary>
    public static IReadOnlyList<SleepSegment> Segments(CareEntry entry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry is { Details: SleepDetails details, Timing: SessionTiming session } ? Segments(details, session.Range, now) : [];
    }

    /// <summary>The time asleep: the session without its wakes.</summary>
    public static TimeSpan Asleep(SleepDetails details, TimeRange range, DateTimeOffset now) =>
        Segments(details, range, now).Aggregate(TimeSpan.Zero, (sum, s) => sum + s.Length);

    /// <summary>A sleep entry's time asleep; for any other session its length; zero for a point.</summary>
    public static TimeSpan Asleep(CareEntry entry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry switch
        {
            { Details: SleepDetails details, Timing: SessionTiming session } => Asleep(details, session.Range, now),
            { Timing: SessionTiming other } => other.Range.Duration(now),
            _ => TimeSpan.Zero,
        };
    }

    /// <summary>The time asleep inside [<paramref name="from"/>, <paramref name="to"/>): a day's share of a sleep.</summary>
    public static TimeSpan AsleepWithin(CareEntry entry, DateTimeOffset from, DateTimeOffset to, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var total = TimeSpan.Zero;
        foreach (var segment in Segments(entry, now))
        {
            var start = segment.Start > from ? segment.Start : from;
            var end = segment.End < to ? segment.End : to;
            if (end > start)
                total += end - start;
        }

        return total;
    }

    /// <summary>
    /// The time asleep inside [<paramref name="from"/>, <paramref name="to"/>) over several sleeps. Sleeps that overlap (the
    /// same one logged on two phones) count once: a baby sleeps one sleep at a time.
    /// </summary>
    public static TimeSpan AsleepWithin(IEnumerable<SleepSegment> segments, DateTimeOffset from, DateTimeOffset to)
    {
        ArgumentNullException.ThrowIfNull(segments);
        var total = TimeSpan.Zero;
        var counted = from;
        foreach (var segment in segments.OrderBy(s => s.Start))
        {
            var start = segment.Start > counted ? segment.Start : counted;
            var end = segment.End < to ? segment.End : to;
            if (end <= start)
                continue;
            total += end - start;
            counted = end;
        }

        return total;
    }

    /// <summary>The time awake inside the sleep: the sum of its wakes.</summary>
    public static TimeSpan Awake(CareEntry entry, DateTimeOffset now) =>
        WakesWithin(entry, now).Aggregate(TimeSpan.Zero, (sum, w) => sum + w.Length);
}
