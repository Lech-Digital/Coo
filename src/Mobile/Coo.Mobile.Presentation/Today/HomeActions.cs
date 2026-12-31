using Coo.Domain.CareLog;
using Coo.Domain.CareLog.Kinds.Diaper;
using Coo.Domain.CareLog.Kinds.Feeding;
using Coo.Domain.CareLog.Kinds.Pump;
using Coo.Domain.CareLog.Kinds.Sleep;
using Coo.Domain.Common;
using Coo.Mobile.Application.CareLog;
using Coo.Mobile.Presentation.Formatting;
using Coo.Mobile.Presentation.Localization;

namespace Coo.Mobile.Presentation.Today;

/// <summary>The household and baby that Today acts on.</summary>
/// <param name="Also">Twins and siblings: "Log for both" is on, and a diaper, bottle or sleep is logged for these babies too.</param>
public sealed record HomeContext(HouseholdId Household, BabyId Baby, IReadOnlyList<BabyId>? Also = null);

/// <summary>The sheet Today shows, if any (Spec 006 §5). Sheets are in-page overlays, never modal pages (§2).</summary>
public enum HomeSheet
{
    None,
    Feed,
    Bottle,
    Diaper,
    PumpYield,
    RecordBirth,

    /// <summary>The baby is asleep: woke up, or still asleep? (Spec 006 §5a).</summary>
    AwakeCheck,

    /// <summary>A timer that ran for more than an hour is stopped: how long was it really?</summary>
    LongTimer,
}

/// <summary>A log that waits for the answer to "woke up or still asleep?" (Spec 006 §5a).</summary>
public sealed record AwakeCheck(EntryId Sleep, DateTimeOffset AsleepSince, Func<Task> Log);

/// <summary>A stop that waits for "how long was it really?": the timer ran so long that it was probably forgotten.</summary>
public sealed record LongTimerCheck(EntryId Timer, string KindCode, DateTimeOffset Since, TimeSpan Length, Func<Task> Stop);

/// <summary>A log finished: a toast to show, or an error message.</summary>
public sealed record ActionOutcome(bool Succeeded, string Message);

/// <summary>
/// Every quick-log action of Spec 006 §5 and §6, on top of the existing use cases. Sections call these; after each,
/// <see cref="Done"/> tells Today to refresh and show the toast.
/// </summary>
public sealed class HomeActions(LogEntry log, ReviseEntry revise, TimeProvider time, UndoService? undo = null)
{
    public HomeContext? Context { get; set; }

    public event EventHandler<ActionOutcome>? Done;

    /// <summary>Raised instead of logging when the baby is asleep; Today asks, then calls <see cref="ResolveAwakeCheckAsync"/>.</summary>
    public event EventHandler<AwakeCheck>? AwakeCheckRequested;

    /// <summary>Set by Today: the running sleep of this baby, if any (Spec 006 §5a).</summary>
    public Func<(EntryId Id, DateTimeOffset Since)?> RunningSleep { get; set; } = () => null;

    /// <summary>Set by Today: this baby's running breast feed, if any, so a side tapped again never starts a second one.</summary>
    public Func<CareEntry?> RunningBreast { get; set; } = () => null;

    /// <summary>"Woke up" ends the sleep now and then logs; "still asleep" only logs.</summary>
    public async Task ResolveAwakeCheckAsync(AwakeCheck check, bool wokeUp)
    {
        ArgumentNullException.ThrowIfNull(check);
        if (wokeUp)
        {
            IsResolvingAwakeCheck = true;
            try
            {
                await EndSessionAsync(check.Sleep);
            }
            finally
            {
                IsResolvingAwakeCheck = false;
            }
        }

        await check.Log();
    }

    /// <summary>A feed, a pumping session or tummy time rarely takes longer: a timer stopped after this was probably forgotten.</summary>
    public static readonly TimeSpan LongTimerAfter = TimeSpan.FromHours(1);

    /// <summary>The answers to <see cref="LongTimerRequested"/>, until the timer ends: when it really ended, or null for now.</summary>
    private readonly Dictionary<EntryId, DateTimeOffset?> _reallyEnded = [];

    /// <summary>Raised instead of stopping a timer that ran for more than an hour; Today asks, then calls <see cref="ResolveLongTimerAsync"/>.</summary>
    public event EventHandler<LongTimerCheck>? LongTimerRequested;

    /// <summary>Set by Today: a running entry by its ID.</summary>
    public Func<EntryId, CareEntry?> RunningEntry { get; set; } = _ => null;

    /// <summary>Stops the timer as if it had ended <paramref name="minutes"/> after its start; null keeps the whole time.</summary>
    public Task ResolveLongTimerAsync(LongTimerCheck check, int? minutes)
    {
        ArgumentNullException.ThrowIfNull(check);
        _reallyEnded[check.Timer] = minutes is { } m ? check.Since.AddMinutes(m) : null;
        return check.Stop();
    }

    /// <summary>Asks first when the timer was probably forgotten; true when it asked, and the stop follows the answer.</summary>
    private bool AsksHowLong(EntryId id, Func<Task> stop)
    {
        if (_reallyEnded.ContainsKey(id) || LongTimerRequested is not { } ask || RunningEntry(id) is not { } entry)
            return false;

        var now = time.GetLocalNow();
        // A paused feed counts its time already; only the side that runs can have been forgotten.
        var since = entry.Details is BreastFeed feed ? feed.Segments[^1] is { End: null } open ? open.Start : now : entry.Timing.OccurredAt;
        if (now - since < LongTimerAfter)
            return false;
        ask(this, new LongTimerCheck(id, entry.KindCode.Value, entry.Timing.OccurredAt, now - entry.Timing.OccurredAt, stop));
        return true;
    }

    /// <summary>When the timer ended: the answer to "how long was it really?", or now.</summary>
    private DateTimeOffset EndOf(EntryId id) => _reallyEnded.Remove(id, out var at) && at is { } ended ? ended : time.GetLocalNow();

    /// <summary>"Woke up" is ending the sleep, and what the parent tapped is logged right after.</summary>
    public bool IsResolvingAwakeCheck { get; private set; }

    /// <summary>A section asks Today to open a sheet; for the pump yield, which session it is for.</summary>
    public event EventHandler<(HomeSheet Sheet, EntryId? Entry)>? SheetRequested;

    public void RequestSheet(HomeSheet sheet) => SheetRequested?.Invoke(this, (sheet, null));

    public void RequestPumpYield(EntryId id)
    {
        _reallyEnded.Remove(id);
        if (!AsksHowLong(id, OpenYield))
            _ = OpenYield();

        Task OpenYield()
        {
            SheetRequested?.Invoke(this, (HomeSheet.PumpYield, id));
            return Task.CompletedTask;
        }
    }

    public void RequestRecordBirth() => SheetRequested?.Invoke(this, (HomeSheet.RecordBirth, null));

    /// <summary>
    /// A breastfeed; with "Log for both" on, a tandem feed: the shown baby on <paramref name="side"/>, the next on the other
    /// side (a third on the first side again). Each runs, switches and stops on its own afterwards.
    /// </summary>
    public Task StartBreastAsync(BreastSide side)
    {
        // A feed runs already: a paused one goes on, and the other side is a switch.
        if (RunningBreast() is { Details: BreastFeed feed } running)
        {
            if (feed.Segments[^1].End is not null)
                return ResumeBreastAsync(running.Id, side);
            if (feed.LastSide != side)
                return SwitchSideAsync(running.Id);
        }

        var now = time.GetLocalNow();
        var other = side == BreastSide.Left ? BreastSide.Right : BreastSide.Left;
        return NeedsAwake(() => LogAsync(
            BreastFeed.Start(side, now), null, EntrySource.Timer, Strings.Get(side == BreastSide.Left ? "Hero.FeedingLeft" : "Hero.FeedingRight"),
            forAll: true, perBaby: i => BreastFeed.Start(i % 2 == 0 ? side : other, now)));
    }

    public Task LogBottleAsync(BottleFeed bottle, Formats formats)
    {
        ArgumentNullException.ThrowIfNull(bottle);
        ArgumentNullException.ThrowIfNull(formats);
        return NeedsAwake(() => LogAsync(bottle, EntryTiming.Point(time.GetLocalNow()), EntrySource.Manual, Strings.Format("Entry.Bottle", Formats.MilkName(bottle.Components), formats.Volume(bottle.Total)), forAll: true));
    }

    public Task LogDiaperAsync(DiaperContents contents) =>
        NeedsAwake(() => LogAsync(new DiaperDetails(contents), EntryTiming.Point(time.GetLocalNow()), EntrySource.Manual, Strings.Format("Entry.Diaper", Formats.Contents(contents)), forAll: true));

    public Task StartSleepAsync() =>
        LogAsync(new SleepDetails(), EntryTiming.Session(TimeRange.Open(time.GetLocalNow())), EntrySource.Timer, Strings.Get("Hero.Sleeping"), forAll: true);

    public Task StartPumpAsync() =>
        LogAsync(new PumpDetails(), EntryTiming.Session(TimeRange.Open(time.GetLocalNow())), EntrySource.Timer, Strings.Get("Hero.Pumping"), caregiver: true);

    public Task StartTummyAsync() =>
        LogAsync(new Coo.Domain.CareLog.Kinds.Development.TummyDetails(), EntryTiming.Session(TimeRange.Open(time.GetLocalNow())), EntrySource.Timer, Strings.Get("Hero.Tummy"), forAll: true);

    public Task SwitchSideAsync(EntryId id) =>
        ReviseAsync(id, (e, v, now) => e.Revise<BreastFeed>(d => d.SwitchSide(time.GetLocalNow()), v, now), Strings.Get("Action.SwitchSide") ?? "Switched side");

    public Task PauseBreastAsync(EntryId id) =>
        ReviseAsync(id, (e, v, now) => e.Revise<BreastFeed>(d => d.Pause(time.GetLocalNow()), v, now), Strings.Get("Hero.FeedingPaused") ?? "Feeding paused");

    public Task ResumeBreastAsync(EntryId id, BreastSide side) =>
        ReviseAsync(id, (e, v, now) => e.Revise<BreastFeed>(d => d.Resume(side, time.GetLocalNow()), v, now), Strings.Get(side == BreastSide.Left ? "Hero.FeedingLeft" : "Hero.FeedingRight"));

    public Task StopBreastAsync(EntryId id)
    {
        if (AsksHowLong(id, () => StopBreastAsync(id)))
            return Task.CompletedTask;
        var end = EndOf(id);
        return ReviseAsync(id, (e, v, now) => e.Revise<BreastFeed>(d => d.Complete(AfterStart(d, end)), v, now), Strings.Get("Kind.Feed"));

        // The answer counts from the feed's start: with an earlier side in it, the last one keeps at least a minute.
        static DateTimeOffset AfterStart(BreastFeed feed, DateTimeOffset end) =>
            feed.Segments[^1] is { End: null } open && end < open.Start.AddMinutes(1) && feed.Segments.Count > 1
                ? open.Start.AddMinutes(1)
                : end;
    }

    /// <summary>
    /// Ends a sleep, or a pumping session with its yield (null when skipped). The yield is a separate revision with its
    /// own stamp from the clock: faking a second stamp inside one revision could later collide with a real one.
    /// </summary>
    public async Task EndSessionAsync(EntryId id, PumpYield? yield = null)
    {
        if (RunningEntry(id)?.Details is Coo.Domain.CareLog.Kinds.Development.TummyDetails && AsksHowLong(id, () => EndSessionAsync(id)))
            return;
        var end = EndOf(id);
        var what = RunningEntry(id)?.Details is Coo.Domain.CareLog.Kinds.Development.TummyDetails ? "Kind.Tummy"
            : yield is null && !IsPump(id) ? "Action.WokeUp" : "Kind.Pump";
        if (yield is not null)
        {
            var withYield = await revise.ExecuteAsync(id, (e, v, now) => e.Revise<PumpDetails>(d => d.WithYield(yield), v, now), CancellationToken.None);
            if (withYield.IsFailure)
            {
                Done?.Invoke(this, new(false, Strings.Error(withYield.Error?.Code)));
                return;
            }
        }

        await ReviseAsync(id, (e, v, now) =>
        {
            var range = TimeRange.Create(((SessionTiming)e.Timing).Range.Start, end);
            return range.IsFailure ? range : e.Retime(EntryTiming.Session(range.Value), v, now);
        }, Strings.Get(what));
    }

    /// <summary>Set by Today: which running entries are pumping sessions, for the toast text.</summary>
    public Func<EntryId, bool> IsPump { get; set; } = _ => false;

    /// <summary>A diaper, a bottle or a breast feed needs the baby awake: if a sleep runs, ask first (Spec 006 §5a).</summary>
    private Task NeedsAwake(Func<Task> log)
    {
        if (RunningSleep() is not { } sleep)
            return log();
        AwakeCheckRequested?.Invoke(this, new AwakeCheck(sleep.Id, sleep.Since, log));
        return Task.CompletedTask;
    }

    /// <param name="forAll">Twins and siblings: with "Log for both" on, the same entry for each of <see cref="HomeContext.Also"/>.</param>
    /// <param name="perBaby">The details for the n-th baby (0 is the shown one) when they differ, as a tandem feed's sides do.</param>
    private async Task LogAsync(
        EntryDetails details, EntryTiming? timing, EntrySource source, string what, bool caregiver = false, bool forAll = false,
        Func<int, EntryDetails>? perBaby = null)
    {
        var context = Context ?? throw new InvalidOperationException("Today has no household or baby yet.");
        BabyId[] babies = caregiver || !forAll || context.Also is not { Count: > 0 } also ? [context.Baby] : [context.Baby, .. also];
        var created = new List<EntryId>();
        var logged = new List<BabyId>();
        Result<CareEntry>? failed = null;
        for (var i = 0; i < babies.Length; i++)
        {
            var subject = caregiver ? EntrySubject.Caregiver(PersonRef.ThisDevicesPerson) : EntrySubject.Baby(babies[i]);
            var result = await log.ExecuteAsync(
                new LogEntryCommand(context.Household, subject, perBaby?.Invoke(i) ?? details, timing, PersonRef.ThisDevicesPerson, source),
                CancellationToken.None);
            if (result.IsFailure)
            {
                failed ??= result;
                continue;
            }

            created.Add(result.Value.Id);
            logged.Add(babies[i]);
        }

        var succeeded = created.Count > 0;
        var message = succeeded ? Strings.Format("Toast.Logged", what) : Strings.Error(failed?.Error?.Code);
        if (succeeded && babies.Length > 1 && BabyNames is { } names)
            message += " · " + string.Join(", ", logged.Select(names));

        // A quick log can be undone for 5 seconds; Undo writes a tombstone for each (Spec 007 §5).
        if (succeeded && undo is not null)
            undo.OfferUndoForLog(created, message);
        Done?.Invoke(this, new(succeeded, undo is not null && succeeded ? "" : message));
    }

    /// <summary>Set by Today: a baby's name, for the toast of a log for several babies.</summary>
    public Func<BabyId, string>? BabyNames { get; set; }

    private async Task ReviseAsync(EntryId id, Func<CareEntry, Coo.Domain.Common.Versioning.HlcStamp, DateTimeOffset, Result> change, string what)
    {
        var result = await revise.ExecuteAsync(id, change, CancellationToken.None);
        Done?.Invoke(this, result.IsSuccess ? new(true, Strings.Format("Toast.Logged", what)) : new(false, Strings.Error(result.Error?.Code)));
    }
}
