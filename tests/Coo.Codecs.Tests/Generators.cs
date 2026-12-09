using Coo.Domain.CareLog;
using Coo.Domain.CareLog.Kinds.Diaper;
using Coo.Domain.CareLog.Kinds.Feeding;
using Coo.Domain.CareLog.Kinds.Growth;
using Coo.Domain.CareLog.Kinds.Health;
using Coo.Domain.CareLog.Kinds.Pump;
using Coo.Domain.CareLog.Kinds.Sleep;
using FsCheck;
using FsCheck.Fluent;

namespace Coo.Codecs.Tests;

/// <summary>
/// One generator of valid details per kind, built through the Domain factories. A test fails if a kind has
/// none, so a new kind cannot skip the round-trip properties (Spec 003 §9).
/// </summary>
internal static class Generators
{
    private static readonly DateTimeOffset Origin = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static IReadOnlyDictionary<string, Gen<EntryDetails>> ByKind { get; } = new Dictionary<string, Gen<EntryDetails>>
    {
        ["feeding"] = Gen.OneOf(BreastFeeds().Select(d => (EntryDetails)d), Bottles().Select(d => (EntryDetails)d)),
        ["diaper"] = Gen.Elements(DiaperContents.Wet, DiaperContents.Dirty, DiaperContents.Mixed)
            .Select(c => (EntryDetails)new DiaperDetails(c)),
        ["sleep"] =
            from kind in Gen.Elements<SleepKindOverride?>(null, SleepKindOverride.Nap, SleepKindOverride.Night)
            from wakes in Gen.Choose(0, 3)
            from gap in Gen.Choose(1, 240)
            from length in Gen.Choose(1, 3_600_000)
            select (EntryDetails)new SleepDetails(kind).WithWakes(Enumerable.Range(0, wakes).Select(i =>
                new SleepWake(Origin.AddMinutes(gap * (i + 1) * 100), Origin.AddMinutes(gap * (i + 1) * 100).AddMilliseconds(length)))).Value,
        ["pump"] = PumpYields().Select(y => (EntryDetails)new PumpDetails(y)),
        ["growth"] =
            (from weight in Gen.Elements<int?>(null, 300, 3_420, 7_015, 30_000)
             from length in Gen.Elements<int?>(null, 200, 512, 1_300)
             from head in Gen.Elements<int?>(null, 200, 345, 600)
             where weight is not null || length is not null || head is not null
             select (EntryDetails)GrowthDetails.Create(weight, length, head).Value),
        ["medicine"] =
            from name in Gen.Elements("Vitamin D", "Paracetamol", "Ibuprofen", "Żelazo", "Amoxicillin")
            from dose in Gen.Elements<string?>(null, "400 IU", "2.5 ml", "1 drop")
            select (EntryDetails)MedicineDetails.Create(name, dose).Value,
        ["temperature"] = Gen.Choose(340, 430).Select(t => (EntryDetails)TemperatureDetails.Create(t / 10m).Value),
        ["vaccine"] = Gen.Elements("DTaP-IPV-Hib-HepB", "MMR", "Rotavirus", "Pneumococcal").Select(n => (EntryDetails)VaccineDetails.Create(n).Value),
        ["bath"] = Gen.Constant((EntryDetails)new Coo.Domain.CareLog.Kinds.Bath.BathDetails()),
        ["tummy"] = Gen.Constant((EntryDetails)new Coo.Domain.CareLog.Kinds.Development.TummyDetails()),
        ["sleepplan"] =
            from goals in Gen.SubListOf(Enum.GetValues<Coo.Domain.Insights.SleepPlanGoal>()).Where(g => g.Count > 0)
            from approach in Gen.Elements(Enum.GetValues<Coo.Domain.Insights.SettlingApproach>())
            from wakeUp in Gen.Elements<TimeOnly?>(null, new TimeOnly(6, 30), new TimeOnly(7, 0))
            from adjusted in Gen.Elements(0, 1, 2)
            from stopped in Gen.Elements<DateOnly?>(null, new DateOnly(2026, 12, 1))
            select (EntryDetails)Coo.Domain.CareLog.Kinds.SleepPlan.SleepPlanDetails.Create(
                goals, approach, wakeUp,
                Enumerable.Range(0, adjusted).Select(i => new Coo.Domain.CareLog.Kinds.SleepPlan.AcceptedAdjustment(
                    new DateOnly(2026, 11, 3).AddDays(7 * i), Coo.Domain.Insights.PlanAdjustmentKind.LongerWindows, 15)),
                stopped).Value,
        ["milkbag"] =
            from ml in Gen.Choose(10, 400)
            from frozen in Gen.Elements(true, false)
            from thawedMs in Gen.Elements<long?>(null, 1793091600123)
            from used in Gen.Elements<DateOnly?>(null, new DateOnly(2026, 11, 5))
            from label in Gen.Elements<string?>(null, "night milk", "Mleko nocne")
            from number in Gen.Elements<int?>(null, 1, 3, 999)
            from container in Gen.Elements(Enum.GetValues<Coo.Domain.CareLog.Kinds.MilkStash.MilkContainer>())
            select (EntryDetails)Coo.Domain.CareLog.Kinds.MilkStash.MilkBagDetails.Create(
                Volume.FromMillilitres(ml).Value,
                frozen && thawedMs is null ? Coo.Domain.CareLog.Kinds.MilkStash.MilkPlace.Freezer : Coo.Domain.CareLog.Kinds.MilkStash.MilkPlace.Fridge,
                thawedMs is { } t ? DateTimeOffset.FromUnixTimeMilliseconds(t) : null, used, null, label, number, container).Value,
        ["solids"] =
            from food in Gen.Elements("Carrot puree", "Banana", "Pindakaas", "Jabłko", "Avocado")
            from amount in Gen.Elements<string?>(null, "3 spoons", "half a jar")
            from reaction in Gen.Elements(Enum.GetValues<Coo.Domain.CareLog.Kinds.Development.SolidsReaction>())
            select (EntryDetails)Coo.Domain.CareLog.Kinds.Development.SolidsDetails.Create(food, amount, reaction).Value,
        ["milestone"] =
            (from code in Gen.Elements([.. Coo.Domain.CareLog.Kinds.Development.MilestoneDetails.Presets, "custom"])
             from title in Gen.Elements<string?>(null, "Clapped hands", "Pierwszy uśmiech")
             where code != "custom" || title is not null
             select (EntryDetails)Coo.Domain.CareLog.Kinds.Development.MilestoneDetails.Create(code, title).Value),
        ["visit"] = Gen.Elements<string?>(null, "Paediatrician", "Midwife", "Consultatiebureau").Select(w => (EntryDetails)VisitDetails.Create(w).Value),
    };

    /// <summary>Instants across a year, at offsets from UTC−12 to UTC+14, including half and quarter hours.</summary>
    public static Gen<DateTimeOffset> Instants() =>
        from minutes in Gen.Choose(0, 525_600)
        from offsetMinutes in Gen.Elements(-720, -420, -210, 0, 60, 120, 330, 345, 840)
        select new DateTimeOffset(Origin.AddMinutes(minutes).DateTime, TimeSpan.Zero).ToOffset(TimeSpan.FromMinutes(offsetMinutes));

    private static Gen<BreastFeed> BreastFeeds() =>
        from start in Instants()
        from sides in Gen.ListOf(Gen.Elements(BreastSide.Left, BreastSide.Right)).Where(l => l.Count is >= 1 and <= 4)
        from durations in Gen.ArrayOf(Gen.Choose(1, 60), 4)
        from gaps in Gen.ArrayOf(Gen.Choose(0, 10), 4)
        from completed in Gen.Elements(true, false)
        from lastOpen in Gen.Elements(true, false)
        select BuildBreast(start, [.. sides], durations, gaps, completed, lastOpen);

    private static BreastFeed BuildBreast(
        DateTimeOffset start, BreastSide[] sides, int[] durations, int[] gaps, bool completed, bool lastOpen)
    {
        var segments = new List<BreastSegment>();
        var cursor = start;
        for (var i = 0; i < sides.Length; i++)
        {
            var end = cursor.AddMinutes(durations[i]);
            var open = !completed && lastOpen && i == sides.Length - 1;
            segments.Add(new BreastSegment(sides[i], cursor, open ? null : end));
            cursor = end.AddMinutes(gaps[i]);
        }

        return BreastFeed.Create(segments, completed).Value;
    }

    private static Gen<BottleFeed> Bottles() =>
        from mixed in Gen.Elements(true, false)
        from first in Volumes(4000)
        from second in Volumes(4000)
        from milk in Gen.Elements(Milk.ExpressedBreastMilk, Milk.Formula)
        select mixed
            ? BottleFeed.Create([new(Milk.ExpressedBreastMilk, first), new(Milk.Formula, second)]).Value
            : BottleFeed.Of(milk, first).Value;

    private static Gen<PumpYield?> PumpYields() =>
        from shape in Gen.Choose(0, 4)
        from left in Volumes(5000)
        from right in Volumes(5000)
        select shape switch
        {
            0 => null,
            1 => PumpYield.BySide(left, null).Value,
            2 => PumpYield.BySide(null, right).Value,
            3 => PumpYield.BySide(left, right).Value,
            _ => (PumpYield?)PumpYield.OfTotal(left),
        };

    /// <summary>0.1 ml steps up to <paramref name="maxTenths"/> tenths.</summary>
    private static Gen<Volume> Volumes(int maxTenths) =>
        Gen.Choose(1, maxTenths).Select(tenths => Volume.FromMillilitres(tenths / 10m).Value);
}
