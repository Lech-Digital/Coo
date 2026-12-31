# Spec 020 — Sleeps again

Status: Accepted

Date: 2026-12-10

Update, 2026-12-31 (1.15.1): the owner took "Sleeps again" off the app (the card, the night button, the notification and the
widget slot, §3): it got in the way after every waking. Saved wakes, sleep merging and the "woke once" text stay.

## 1. Why

A baby who stirs between sleep cycles is often back asleep within minutes. Parents tap "Woke up", the baby settles,
and they start a new sleep. The day then shows two short naps instead of one with a short wake, so the nap count, the
longest stretch, the wake windows and the predictions built on them are all wrong. Until now, the only fixes were to
delete one sleep and stretch the other, which also counts the time awake as sleep.

## 2. What a parent gets

1. **Sleeps again**: for 30 minutes after "Woke up", Today shows "Woke at 14:05 · 6 m ago" with one big "Sleeps
   again" button. At night it is a ringed quick action, and it also appears on the lock-screen notification and in the
   widget's sleep slot. One tap continues the same sleep; the time awake is kept as a wake inside it.
2. **Merge**: the edit form of a sleep offers "Merge with the sleep before / after" when the other sleep is at most
   60 minutes away. Both become one sleep, and the gap becomes a wake.
3. **Honest totals**: everywhere a sleep's length is shown or counted, it is the time asleep, without the wakes, and
   the sleep says "woke 2 times · 12 m awake".

Both actions can be undone from the toast.

## 3. Sleeps again

- Offered while the baby's latest sleep ended at most `SleepThresholds.SleepsAgainWindow` (30 min) ago, and no sleep is
  running (`SleepMerge.CanSleepAgain`, `SleepsAgain.Offer`).
- The tap reopens that sleep (one write, one version, so it syncs as an ordinary change) and adds the wake from
  "Woke up" to now. A wake shorter than `ShortestWake` (1 min) is dropped, so a mistaken "Woke up" undoes cleanly.
- After the window, a "Sleeps again" tap from a stale notification or the widget starts a new sleep, as "Sleep" would.
- Undo restores the details, timing and note it replaced, unless the sleep was changed since (on this phone or
  another).

## 4. Merging two sleeps

- Allowed for two sleeps of the same baby, both ended, not overlapping, at most `MergeGapAtMost` (60 min) apart, not
  read-only, and together within `MaxWakes` (48) wakes (`SleepMerge.Plan`).
- The earlier sleep survives: it runs to the later one's end, keeps both sleeps' wakes plus the gap as a new wake, and
  the notes are joined with " · ". The later one is deleted (a tombstone). Both changes are written together.
- The kind override (nap/night) of the earlier one wins.

## 5. Time asleep

- `SleepDetails.Wakes` holds the wakes, each a start and end to the millisecond, ordered and not overlapping.
- `SleepTime` clips wakes to the session when reading (a wake reaching the end is dropped, since that is not sleep
  again). Asleep time is the session minus the clipped wakes; segments are the asleep pieces between them.
- The asleep time is used in: Today's totals and running clock, the day chart (one block per segment), the Log, Stats and
  trends, the sleep pattern, the wake windows and predictions (`SleepSpan.Length`, `LongestStretch`, night wakings
  count the wakes inside a night), the handover, the PDF report, the CSV export (a "Woke during sleep" column), and
  the Advisor's context.
- Editing a sleep's start or end keeps the wakes that still fit (`FittedTo`).

## 6. Sync and older phones

- `wakes` is an optional additive field of sleep details v1 (ADR 0010): no version bump, no server schema or API change.
  It is written only when there are wakes.
- An older app keeps the field it does not know (`MergeUnknownProperties`), so a sleep it edits keeps its wakes. It
  shows and counts the whole session as sleep.
- The Domain validates only the wakes themselves, not that they lie inside the session, so a session that an old app
  shortened is still valid; readers clip.
- Conflicts are last writer wins per record, as for any edit. Two parents tapping "Sleeps again" on the same sleep
  converge on one of them.
- Day boundaries and DST use `DayMath`, as all totals do.

## 7. Not in this spec

- Editing single wakes in the form (they are listed, read only).
- The wakes in a CSV import (a sleep imports without them).
- Wake counts in the PDF report (its totals already exclude them).
