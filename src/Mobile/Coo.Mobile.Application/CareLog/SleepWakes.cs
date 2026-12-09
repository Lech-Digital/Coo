using Coo.Domain.CareLog;
using Coo.Domain.CareLog.Kinds.Sleep;
using Coo.Domain.Common;
using Coo.Domain.Common.Versioning;

namespace Coo.Mobile.Application.CareLog;

/// <summary>
/// What a sleep looked like before "Sleeps again" or a merge changed it, so Undo can put it back. <see cref="ChangedVersion"/>
/// is its version right after the change: a newer one means someone (the other phone) changed it since, and Undo leaves it.
/// </summary>
public sealed record SleepChangeReceipt(
    EntryId SleepId, EntryDetails PreviousDetails, EntryTiming PreviousTiming, Note? PreviousNote, HlcStamp ChangedVersion, EntryId? DeletedId = null);

/// <summary>
/// The sleep that just ended, if "Sleeps again" applies to it now (Spec 020 §3): the latest sleep of the baby, ended at most
/// <see cref="SleepThresholds.SleepsAgainWindow"/> ago, with no sleep running.
/// </summary>
public static class SleepsAgain
{
    public static CareEntry? Offer(TodaySummary? today, DateTimeOffset now) =>
        today is { LastSleep: { } last } && !today.Running.Any(e => e.Details is SleepDetails) && SleepMerge.CanSleepAgain(last, now)
            ? last
            : null;
}

/// <summary>
/// "Sleeps again" (Spec 020 §3): the sleep that just ended runs on, and the time since it ended is kept as a wake inside it,
/// not counted as sleep. One write, so it syncs as one ordinary change (ADR 0002): the other phone sees the sleep running again.
/// </summary>
public sealed class SleepAgain(ICareLogStore store, IVersionClock clock, TimeProvider time, ILogAccess? permission = null)
{
    public async Task<Result<SleepChangeReceipt>> ExecuteAsync(EntryId id, CancellationToken cancellationToken)
    {
        if (await store.FindAsync(id, cancellationToken) is not LiveEntry { Entry: { IsDeleted: false } sleep })
            return Result<SleepChangeReceipt>.Failure(ApplicationErrors.EntryNotEditable);
        if (permission is not null && !await permission.CanLogAsync(sleep.HouseholdId, cancellationToken))
            return Result<SleepChangeReceipt>.Failure(ApplicationErrors.ViewOnly);

        var now = time.GetUtcNow();
        var again = SleepMerge.SleepAgain(sleep, now);
        if (again.IsFailure)
            return Result<SleepChangeReceipt>.Failure(again.Error!);

        var (details, timing, note) = (sleep.Details, sleep.Timing, sleep.Note);
        var reshaped = sleep.Reshape(again.Value.Details, again.Value.Timing, await clock.NextAsync(cancellationToken), now);
        if (reshaped.IsFailure)
            return Result<SleepChangeReceipt>.Failure(reshaped.Error!);

        await store.SaveAsync(sleep, cancellationToken);
        return new SleepChangeReceipt(sleep.Id, details, timing, note, sleep.Version);
    }
}

/// <summary>A merge that happened, or why it did not. Exactly one is set.</summary>
public sealed record MergeSleepsResult(SleepChangeReceipt? Merged, SleepMergeRefusal? Refusal)
{
    public bool IsMerged => Merged is not null;
}

/// <summary>
/// Merges two sleeps with a short wake between them into one (Spec 020 §4): the earlier is revised to run to the later one's
/// end with the gap kept as a wake, and the later is deleted, in one transaction with the outbox rows.
/// </summary>
public sealed class MergeSleeps(ICareLogStore store, Coo.Mobile.Application.Sync.ISyncStore sync, IVersionClock clock, TimeProvider time)
{
    public async Task<MergeSleepsResult> ExecuteAsync(EntryId a, EntryId b, CancellationToken cancellationToken)
    {
        if (await store.FindAsync(a, cancellationToken) is not LiveEntry { Entry: var first }
            || await store.FindAsync(b, cancellationToken) is not LiveEntry { Entry: var second })
            return new(null, SleepMergeRefusal.ReadOnly);

        var now = time.GetUtcNow();
        var rejected = await Rejections.CareEntryIdsAsync(sync, first.HouseholdId, cancellationToken);
        var outcome = SleepMerge.Plan(first, second, e => rejected.Contains(e.Id), now);
        if (outcome.Plan is not { } plan)
            return new(null, outcome.Refusal!.Value);

        var survivor = plan.SurvivorId == first.Id ? first : second;
        var (details, timing, note) = (survivor.Details, survivor.Timing, survivor.Note);
        var reshaped = survivor.Reshape(plan.Details, plan.Timing, await clock.NextAsync(cancellationToken), now);
        if (reshaped.IsFailure)
            throw new InvalidOperationException($"A planned sleep merge failed the entry's rules: {reshaped.Error!.Code}.");
        if (survivor.Note != plan.Note)
            survivor.SetNote(plan.Note, await clock.NextAsync(cancellationToken));

        var delete = new EntryVersion(plan.DeletedId, await clock.NextAsync(cancellationToken));
        return await store.WriteAllAsync(new CareLogWrites([survivor], [delete], []), cancellationToken)
            ? new(new SleepChangeReceipt(survivor.Id, details, timing, note, survivor.Version, plan.DeletedId), null)
            : new(null, SleepMergeRefusal.ReadOnly);
    }
}

/// <summary>
/// Undoes "Sleeps again" or a sleep merge: the sleep gets its previous details, times and note back, and a merged-away sleep
/// comes back, each with a new version, in one transaction. A sleep changed since (on the other phone) keeps that change.
/// </summary>
public sealed class UndoSleepChange(ICareLogStore store, IVersionClock clock, TimeProvider time)
{
    /// <returns>False when nothing was written.</returns>
    public async Task<bool> ExecuteAsync(SleepChangeReceipt receipt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var saves = new List<CareEntry>(1);
        if (await store.FindAsync(receipt.SleepId, cancellationToken) is LiveEntry { Entry: { IsDeleted: false } sleep }
            && sleep.Version == receipt.ChangedVersion)
        {
            var changed = sleep.Reshape(receipt.PreviousDetails, receipt.PreviousTiming, await clock.NextAsync(cancellationToken), time.GetUtcNow()).IsSuccess;
            if (sleep.Note != receipt.PreviousNote)
                changed |= sleep.SetNote(receipt.PreviousNote, await clock.NextAsync(cancellationToken)).IsSuccess;
            if (changed)
                saves.Add(sleep);
        }

        var restores = new List<EntryVersion>(1);
        if (receipt.DeletedId is { } deleted && await store.FindAsync(deleted, cancellationToken) is LiveEntry { Entry.IsDeleted: true })
            restores.Add(new EntryVersion(deleted, await clock.NextAsync(cancellationToken)));

        return (saves.Count > 0 || restores.Count > 0)
            && await store.WriteAllAsync(new CareLogWrites(saves, [], restores), cancellationToken);
    }
}
