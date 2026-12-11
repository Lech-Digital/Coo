namespace Coo.Mobile.Components;

/// <summary>
/// Full screen (owner, 1.13.0: "no more status bar strip in other colours"): the pages in the Shell draw under the status
/// bar, so the wash, a sheet's veil and the page's own colour reach the top edge instead of stopping under a strip in the
/// window's plain ground colour. The window pads every other edge (MainActivity); this pads only what must stay readable.
/// </summary>
/// <remarks>
/// The status bar's height is known before the first frame and fixed while Coo runs, so each page gets it as padding when
/// it is created and never moves afterwards: no per-page safe area, which drew one frame without it and then jumped on
/// every tab switch (Pixel 10). Behind the padding, <see cref="Backdrop"/> and <see cref="Sheet"/> reach up into it.
/// </remarks>
public static class StatusBarSpace
{
    /// <summary>The status bar's height, in device-independent units; 0 until the window reports it.</summary>
    public static double Top { get; private set; }

    /// <summary>The height changed (first report, or a cutout appearing on rotation).</summary>
    public static event Action? Changed;

    public static void Report(double top)
    {
        if (Math.Abs(top - Top) < 0.5)
            return;
        Top = top;
        Changed?.Invoke();
        if (Microsoft.Maui.Controls.Application.Current is null || Shell.Current is not { } shell)
            return;
        foreach (var section in shell.Items.SelectMany(i => i.Items))
        {
            foreach (var page in section.Stack.OfType<Page>())
                Pad(page);
            foreach (var content in section.Items)
            {
                if ((content as IShellContentController).Page is { } root)
                    Pad(root);
            }
        }
    }

    /// <summary>
    /// Keeps a view reaching up under the status bar (its margins set from the height by <paramref name="apply"/>) while it is on screen, also if the height is only reported after the view was made.
    /// </summary>
    public static void Reach(View view, Action<double> apply)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(apply);
        void Update() => view.Dispatcher.Dispatch(() => apply(Top));
        apply(Top);
        view.HandlerChanged += (_, _) =>
        {
            Changed -= Update;
            if (view.Handler is not null)
            {
                Changed += Update;
                apply(Top);
            }
        };
    }

    /// <summary>
    /// Pads a page in the Shell (a tab's page or one opened on it) clear of the status bar. Modal pages have their own
    /// window, and the page before the Shell is the start-up splash: both are left as they are.
    /// </summary>
    public static void Pad(Page page)
    {
        if (page is not ContentPage content || content.Parent is not (ShellContent or ShellSection))
            return;
        if (Math.Abs(content.Padding.Top - Top) > 0.1)
            content.Padding = new Thickness(content.Padding.Left, Top, content.Padding.Right, content.Padding.Bottom);
    }
}
