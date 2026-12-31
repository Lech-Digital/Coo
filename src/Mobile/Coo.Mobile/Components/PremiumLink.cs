using Coo.Mobile.Application.Billing;
using Coo.Mobile.Pages;
using Coo.Mobile.Presentation.Localization;

namespace Coo.Mobile.Components;

/// <summary>The way to Premium from where a parent meets its limits: a button, or a dialog's answer, to the Premium page.</summary>
public static class PremiumLink
{
    /// <summary>Play answers in a moment or not at all; the words wait no longer than this.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    private static IServiceProvider Services => IPlatformApplication.Current!.Services;

    /// <summary>"See Mochi Premium"; "Try 7 days free" once Play says this account still has the trial.</summary>
    public static Button Create(Func<Task>? thenAsync = null)
    {
        var button = new Button { Text = Strings.Get("Premium.See"), HorizontalOptions = LayoutOptions.Start };
        button.SetDynamicResource(VisualElement.StyleProperty, "GhostButton");
        button.Clicked += async (_, _) =>
        {
            await OpenAsync(button);
            if (thenAsync is not null)
                await thenAsync();
        };
        _ = RelabelAsync(button);
        return button;
    }

    /// <summary>The words for the button, waiting a moment for Play.</summary>
    public static async Task<string> LabelAsync()
    {
        var asking = Services.GetRequiredService<PremiumInvite>().HasTrialAsync();
        var trial = await Task.WhenAny(asking, Task.Delay(Patience)) == asking && await asking;
        return Strings.Get(trial ? "Premium.StartTrial" : "Premium.See");
    }

    /// <summary>
    /// Opens the Premium page over the page <paramref name="from"/> is on. Play's question about the trial ends first:
    /// it closes the billing connection when it is done, which the page is about to use.
    /// </summary>
    public static async Task OpenAsync(Element from)
    {
        ArgumentNullException.ThrowIfNull(from);
        await LabelAsync();
        var element = from;
        while (element is not null and not Page)
            element = element.Parent;
        if (element is Page page)
            await page.Navigation.PushAsync(Services.GetRequiredService<PremiumPage>());
    }

    private static async Task RelabelAsync(Button button) => button.Text = await LabelAsync();
}
