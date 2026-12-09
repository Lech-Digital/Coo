using System.Text.Json.Serialization;

namespace Coo.Contracts.CareLog.Kinds.Sleep;

/// <summary><c>sleep</c> v1 (Spec 003 §4.3; <see cref="Wakes"/> added by Spec 020 as an optional field, ADR 0010 §8).</summary>
public sealed record SleepDetailsV1
{
    [JsonPropertyName("v")]
    public required int V { get; init; }

    /// <summary><c>"nap"</c> or <c>"night"</c>; absent when the classifier decides.</summary>
    public string? KindOverride { get; init; }

    /// <summary>
    /// The short times awake inside the sleep, in order; absent when there are none. Older apps do not know it and carry
    /// it over untouched when they edit the sleep (ADR 0010 §3.2).
    /// </summary>
    public IReadOnlyList<SleepWakeV1>? Wakes { get; init; }
}

public sealed record SleepWakeV1
{
    public required DateTimeOffset Start { get; init; }

    public required DateTimeOffset End { get; init; }
}
