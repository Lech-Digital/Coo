using System.Text.Json.Serialization.Metadata;
using Coo.Contracts.CareLog.Kinds.Sleep;
using Coo.Domain.CareLog;
using Coo.Domain.CareLog.Kinds.Sleep;

namespace Coo.Codecs.Kinds;

/// <summary><c>sleep</c> v1 (Spec 003 §4.3).</summary>
internal sealed class SleepCodec : EntryDetailsCodec<SleepDetails, SleepDetailsV1>
{
    public static readonly SleepCodec Instance = new();

    private static readonly StringEnum<SleepKindOverride> Overrides =
        new(("nap", SleepKindOverride.Nap), ("night", SleepKindOverride.Night));

    private SleepCodec()
    {
    }

    public override EntryKindCode Kind => SleepKind.Instance.Code;

    public override int CurrentVersion => 1;

    protected override JsonTypeInfo<SleepDetailsV1> TypeInfo => CodecJson.Context.SleepDetailsV1;

    protected override SleepDetailsV1 ToDto(SleepDetails details) =>
        new()
        {
            V = 1,
            KindOverride = details.KindOverride is { } kind ? Overrides.Code(kind) : null,
            // Absent when there are none, so a sleep without wakes is stored byte for byte as before Spec 020.
            Wakes = details.Wakes.Count == 0 ? null : [.. details.Wakes.Select(w => new SleepWakeV1 { Start = w.Start, End = w.End })],
        };

    protected override DecodeOutcome FromDto(SleepDetailsV1 dto)
    {
        SleepKindOverride? kind = null;
        if (dto.KindOverride is not null)
        {
            if (!Overrides.TryParse(dto.KindOverride, out var parsed))
                return new Unrepresentable(DecodeReasons.UnknownValue("kindOverride"));
            kind = parsed;
        }

        var details = new SleepDetails(kind);
        if (dto.Wakes is not { } wakes)
            return Ok(details);

        // Stored as written: wakes out of order, overlapping or of no length are broken data, not something to tidy up.
        var mapped = wakes.Select(w => new SleepWake(w.Start, w.End)).ToList();
        if (!mapped.SequenceEqual(mapped.OrderBy(w => w.Start)))
            return new Malformed(SleepErrors.WakesInvalid);
        var withWakes = details.WithWakes(mapped);
        return withWakes.IsSuccess ? Ok(withWakes.Value) : new Malformed(withWakes.Error!.Code);
    }
}
