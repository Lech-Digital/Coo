namespace Coo.Mobile.Presentation;

/// <summary>
/// Keeps what a view model shows when a refresh brings the same thing again. A list is compared by its items, not by
/// reference, so the property raises no change and the page does not redraw: Stats was rebuilt on every visit, the
/// main cost of a tab switch on a slower phone.
/// </summary>
public static class Unchanged
{
    /// <summary><paramref name="current"/> when <paramref name="next"/> holds the same items in the same order, else <paramref name="next"/>.</summary>
    public static IReadOnlyList<T> Keep<T>(IReadOnlyList<T> current, IReadOnlyList<T> next)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(next);
        return ReferenceEquals(current, next) || current.SequenceEqual(next) ? current : next;
    }
}
