using Coo.Domain.CareLog.Duplicates;
using Coo.Domain.CareLog.Plausibility;
using Coo.Domain.Common;

namespace Coo.Domain.CareLog.Kinds.Sleep;

/// <summary>The person's own label for a sleep, which always beats the classifier (ADR 0008 §3).</summary>
public enum SleepKindOverride
{
    Nap,
    Night,
}

/// <summary>
/// A short time awake inside one sleep (Spec 020): the baby woke and fell asleep again, and the parent kept it one sleep
/// ("Sleeps again", or two sleeps merged). Held to the millisecond, like a breast segment, so the stored and synced
/// instants always match.
/// </summary>
public sealed record SleepWake
{
    private readonly DateTimeOffset _start;
    private readonly DateTimeOffset _end;

    public SleepWake(DateTimeOffset start, DateTimeOffset end)
    {
        Start = start;
        End = end;
    }

    public DateTimeOffset Start
    {
        get => _start;
        init => _start = ToMillisecond(value);
    }

    public DateTimeOffset End
    {
        get => _end;
        init => _end = ToMillisecond(value);
    }

    public TimeSpan Length => End - Start;

    private static DateTimeOffset ToMillisecond(DateTimeOffset value) => value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMillisecond));
}

/// <summary>
/// A sleep (Spec 001 §7.4). The session is open while the baby sleeps. <see cref="Wakes"/> are the short times awake
/// inside it (Spec 020): the session still runs from the first start to the last end, and the time asleep leaves them
/// out (<see cref="SleepTime"/>).
/// </summary>
/// <remarks>
/// A wake is never checked against the session here: a phone on an older version keeps the wakes it does not know
/// (ADR 0010 §3.2) when it moves the start or the end, and the server must still accept that. A wake outside the session
/// is clipped away when read (<see cref="SleepTime"/>), and this version's own writes drop it (<see cref="FittedTo"/>).
/// </remarks>
public sealed record SleepDetails(SleepKindOverride? KindOverride = null) : EntryDetails
{
    private readonly IReadOnlyList<SleepWake> _wakes = [];

    /// <summary>In order, not overlapping, each at least a millisecond long (<see cref="SleepKind"/> validates it).</summary>
    public IReadOnlyList<SleepWake> Wakes
    {
        get => _wakes;
        init => _wakes = value is null ? [] : [.. value];
    }

    public Result<SleepDetails> WithKindOverride(SleepKindOverride? kindOverride) => this with { KindOverride = kindOverride };

    /// <summary>The same sleep with these wakes (in any order); fails when they overlap or one has no length.</summary>
    public Result<SleepDetails> WithWakes(IEnumerable<SleepWake> wakes)
    {
        ArgumentNullException.ThrowIfNull(wakes);
        var next = this with { Wakes = [.. wakes.OrderBy(w => w.Start)] };
        var check = SleepKind.CheckWakes(next.Wakes);
        return check.IsSuccess ? Result<SleepDetails>.Ok(next) : Result<SleepDetails>.Failure(check.Error!);
    }

    /// <summary>The wakes that fall inside <paramref name="range"/>, clipped to it: what this version writes.</summary>
    public SleepDetails FittedTo(TimeRange range, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(range);
        var fitted = SleepTime.WakesWithin(this, range, now);
        return fitted.SequenceEqual(Wakes) ? this : this with { Wakes = fitted };
    }

    public bool Equals(SleepDetails? other) =>
        other is not null && KindOverride == other.KindOverride && Wakes.SequenceEqual(other.Wakes);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(KindOverride);
        foreach (var wake in Wakes)
            hash.Add(wake);
        return hash.ToHashCode();
    }
}

public static class SleepErrors
{
    public const string TooLong = "sleep.too-long";

    /// <summary>Checked by the application's EndSleep command, so a double tap does not move the end.</summary>
    public const string AlreadyEnded = "sleep.already-ended";

    /// <summary>A sleep's wakes overlap, are out of order, have no length, or are too many.</summary>
    public const string WakesInvalid = "sleep.wakes-invalid";

    /// <summary>"Sleeps again" on a sleep that still runs, or longer than <see cref="SleepThresholds.SleepsAgainWindow"/> after it ended.</summary>
    public const string NotJustWoken = "sleep.not-just-woken";
}

public static class SleepThresholds
{
    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(24);
    public static readonly TimeSpan LongWarning = TimeSpan.FromHours(16);
    public static readonly TimeSpan RunningLongAfter = TimeSpan.FromHours(16);

    /// <summary>
    /// How long after "Woke up" Today offers "Sleeps again" (Spec 020 §3). A baby who stirs between sleep cycles (about
    /// 30 to 50 minutes long in infants) and resettles within half an hour has had one interrupted sleep, not two; after
    /// that the time awake is a wake window of its own, and a new sleep is the honest log.
    /// </summary>
    public static readonly TimeSpan SleepsAgainWindow = TimeSpan.FromMinutes(30);

    /// <summary>The longest time awake between two sleeps that may still be merged into one (Spec 020 §4).</summary>
    public static readonly TimeSpan MergeGapAtMost = TimeSpan.FromMinutes(60);

    /// <summary>A shorter time awake is a slip of the thumb ("Woke up" by mistake), not a wake: it is not recorded.</summary>
    public static readonly TimeSpan ShortestWake = TimeSpan.FromMinutes(1);

    /// <summary>More wakes than this in one sleep is not one sleep any more; it also bounds the stored document.</summary>
    public const int MaxWakes = 48;
}

/// <summary>The <c>sleep</c> kind.</summary>
public sealed class SleepKind : EntryKind<SleepDetails>
{
    public static readonly SleepKind Instance = new();

    private SleepKind()
    {
    }

    public override EntryKindCode Code { get; } = EntryKindCode.Known("sleep");

    public override SubjectType Subject => SubjectType.Baby;

    public override TimeSpan? RunningLongAfter => SleepThresholds.RunningLongAfter;

    public override DuplicateRule Duplicates => DuplicateRule.Overlapping;

    protected override TimingRule TimingFor(SleepDetails details) => TimingRule.SessionOnly;

    protected override Result Validate(SleepDetails details, EntryTiming timing) =>
        timing is SessionTiming { Range.End: { } end } session && end - session.Range.Start > SleepThresholds.MaxDuration
            ? Result.Failure(SleepErrors.TooLong)
            : CheckWakes(details.Wakes);

    protected override IEnumerable<Warning> Plausibility(SleepDetails details, EntryTiming timing, PlausibilityContext context)
    {
        if (timing is SessionTiming { Range.End: not null } session && session.Range.Duration(context.Now) > SleepThresholds.LongWarning)
            yield return PlausibilityCodes.SleepLong;
    }

    internal static Result CheckWakes(IReadOnlyList<SleepWake> wakes)
    {
        if (wakes.Count > SleepThresholds.MaxWakes)
            return Result.Failure(SleepErrors.WakesInvalid);
        for (var i = 0; i < wakes.Count; i++)
        {
            if (wakes[i].End <= wakes[i].Start || (i > 0 && wakes[i].Start < wakes[i - 1].End))
                return Result.Failure(SleepErrors.WakesInvalid);
        }

        return Result.Success;
    }
}
