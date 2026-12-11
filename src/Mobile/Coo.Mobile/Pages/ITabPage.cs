namespace Coo.Mobile.Pages;

/// <summary>
/// A page at the root of a tab. Every tab opens fresh (owner, 1.13.0): leaving one puts it back at its top with its
/// sheets closed, so the next visit starts where the page starts, not halfway down an old scroll.
/// </summary>
public interface ITabPage
{
    /// <summary>Back to the top, sheets closed. Called as the tab is left, so nothing jumps on the way back.</summary>
    void OpenFresh();
}
