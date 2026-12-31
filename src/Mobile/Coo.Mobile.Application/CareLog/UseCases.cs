using Coo.Domain.CareLog;
using Coo.Domain.Common;
using Coo.Domain.Common.Versioning;
using Coo.Mobile.Application.Sync;

namespace Coo.Mobile.Application.CareLog;

/// <summary>What to log. The kind comes from <see cref="Details"/>; <see cref="Timing"/> is omitted for kinds that derive it.</summary>
public sealed record LogEntryCommand(
    HouseholdId Household,
    EntrySubject Subject,
    EntryDetails Details,
    EntryTiming? Timing,
    PersonRef LoggedBy,
    EntrySource Source,
    Note? Note = null);

/// <summary>
/// Logs a new entry (Spec 004 §3). A Domain error comes back unchanged, and nothing is written; so does a family this
/// person only follows (<see cref="ILogAccess"/>), whichever button or widget asked.
/// </summary>
public sealed class LogEntry(ICareLogStore store, IVersionClock clock, TimeProvider time, ILogAccess? permission = null)
{
    /// <summary>Timers start one at a time, so a double tap cannot pass the "already running" check twice.</summary>
    private static readonly SemaphoreSlim Starting = new(1, 1);

    public async Task<Result<CareEntry>> ExecuteAsync(LogEntryCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (permission is not null && !await permission.CanLogAsync(command.Household, cancellationToken))
            return Result<CareEntry>.Failure(ApplicationErrors.ViewOnly);

        var now = time.GetUtcNow();
        var version = await clock.NextAsync(cancellationToken);
        var created = CareEntry.Create(
            new EntryId(Guid.CreateVersion7(now)), command.Household, command.Subject, command.Details, command.Timing,
            command.LoggedBy, command.Source, version, now, command.Note);

        if (created.IsFailure)
            return created;
        if (!RunningTimers.IsTimer(created.Value))
        {
            await store.SaveAsync(created.Value, cancellationToken);
            return created;
        }

        await Starting.WaitAsync(cancellationToken);
        try
        {
            if ((await RunningTimers.SameAsAsync(store, created.Value, now, cancellationToken)).Count > 0)
                return Result<CareEntry>.Failure(ApplicationErrors.AlreadyRunning);
            await store.SaveAsync(created.Value, cancellationToken);
            return created;
        }
        finally
        {
            Starting.Release();
        }
    }
}

/// <summary>
/// Changes a live entry: <c>(entry, version, now) =&gt; entry.Revise&lt;BreastFeed&gt;(d =&gt; d.SwitchSide(now), version, now)</c>.
/// Read-only and quarantined entries cannot be revised.
/// </summary>
public sealed class ReviseEntry(ICareLogStore store, IVersionClock clock, TimeProvider time, ILogAccess? permission = null)
{
    public async Task<Result<CareEntry>> ExecuteAsync(
        EntryId id, Func<CareEntry, HlcStamp, DateTimeOffset, Result> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);

        var stored = await store.FindAsync(id, cancellationToken);
        if (stored is null)
            return Result<CareEntry>.Failure(ApplicationErrors.EntryNotFound);
        if (stored is not LiveEntry { Entry: var entry })
            return Result<CareEntry>.Failure(ApplicationErrors.EntryNotEditable);
        if (permission is not null && !await permission.CanLogAsync(entry.HouseholdId, cancellationToken))
            return Result<CareEntry>.Failure(ApplicationErrors.ViewOnly);

        var now = time.GetUtcNow();
        var wasRunning = RunningTimers.IsTimer(entry);
        var result = change(entry, await clock.NextAsync(cancellationToken), now);
        if (result.IsFailure)
            return Result<CareEntry>.Failure(result.Error!);

        var isRunning = RunningTimers.IsTimer(entry);
        if (wasRunning == isRunning)
        {
            await store.SaveAsync(entry, cancellationToken);
            return entry;
        }

        var others = await RunningTimers.SameAsAsync(store, entry, now, cancellationToken);
        if (isRunning && others.Count > 0)
            return Result<CareEntry>.Failure(ApplicationErrors.AlreadyRunning);

        // Two phones can each start the same sleep before they sync. Ending it ends that second timer too.
        var repeats = isRunning ? [] : others.Where(o => RunningTimers.IsRepeatOf(o, entry)).ToList();
        if (repeats.Count == 0)
        {
            await store.SaveAsync(entry, cancellationToken);
            return entry;
        }

        var deletes = new List<EntryVersion>(repeats.Count);
        foreach (var repeat in repeats)
            deletes.Add(new EntryVersion(repeat.Id, await clock.NextAsync(cancellationToken)));
        if (!await store.WriteAllAsync(new CareLogWrites([entry], deletes, []), cancellationToken))
            await store.SaveAsync(entry, cancellationToken);
        return entry;
    }
}

/// <summary>
/// Writes a care entry the server rejected (ADR 0002 §5) again, unchanged, with a new version, so the next push offers it
/// once more: Edit, then Save, recovers it even when nothing was changed. An entry that was not rejected is left alone.
/// </summary>
public sealed class ResubmitRejectedEntry(ICareLogStore store, ISyncStore sync, IVersionClock clock)
{
    /// <returns>The entry as written, or null when nothing was written.</returns>
    public async Task<CareEntry?> ExecuteAsync(EntryId id, CancellationToken cancellationToken)
    {
        if (await store.FindAsync(id, cancellationToken) is not LiveEntry { Entry: { IsDeleted: false } entry })
            return null;
        if (!(await Rejections.CareEntryIdsAsync(sync, entry.HouseholdId, cancellationToken)).Contains(id))
            return null;

        // The same note again: a new version, every field (a feed's exact segments too) as it is.
        if (entry.SetNote(entry.Note, await clock.NextAsync(cancellationToken)).IsFailure)
            return null;
        await store.SaveAsync(entry, cancellationToken);
        return entry;
    }
}

/// <summary>Deletes any stored entry: live, read-only or quarantined. Nothing gets stuck (Spec 004 §5).</summary>
public sealed class DeleteEntry(ICareLogStore store, IVersionClock clock, ILogAccess? permission = null)
{
    public async Task<Result> ExecuteAsync(EntryId id, CancellationToken cancellationToken)
    {
        var stored = await store.FindAsync(id, cancellationToken);
        if (stored is null)
            return Result.Failure(ApplicationErrors.EntryNotFound);
        if (permission is not null && stored is LiveEntry { Entry: var live } && !await permission.CanLogAsync(live.HouseholdId, cancellationToken))
            return Result.Failure(ApplicationErrors.ViewOnly);
        if (stored is LiveEntry { Entry.IsDeleted: true })
            return Result.Failure(RecordErrors.AlreadyDeleted);

        var deleted = await store.DeleteAsync(id, await clock.NextAsync(cancellationToken), cancellationToken);
        return deleted ? Result.Success : Result.Failure(RecordErrors.AlreadyDeleted);
    }
}

/// <summary>The stored entries in a window, newest first.</summary>
public sealed class GetEntries(ICareLogStore store)
{
    public Task<IReadOnlyList<StoredEntry>> ExecuteAsync(
        HouseholdId household, DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken cancellationToken) =>
        store.ListAsync(household, windowStart, windowEnd, cancellationToken);
}
