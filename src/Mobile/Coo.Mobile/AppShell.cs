using Coo.Mobile.Pages;
using Coo.Mobile.Presentation.Localization;

namespace Coo.Mobile;

/// <summary>Five tabs: Today, Log, Stats, Advisor and Settings (Spec 006 §2, Spec 009 §2), styled as the design system's bottom navigation.</summary>
public sealed class AppShell : Shell
{
    private static readonly string[] TitleKeys = ["Tab.Today", "Tab.Log", "Tab.Stats", "Tab.Advisor", "Tab.Settings"];

    /// <summary>The tab being left, put back to its start once the switch is done.</summary>
    private ShellSection? _leaving;

    public AppShell(IServiceProvider services)
    {
        SetDynamicResource(BackgroundColorProperty, "Ground");
        SetDynamicResource(TabBarBackgroundColorProperty, "Surface");
        SetDynamicResource(TabBarForegroundColorProperty, "Accent");
        SetDynamicResource(TabBarTitleColorProperty, "Accent");
        SetDynamicResource(TabBarUnselectedColorProperty, "Ink2");
        FlyoutBehavior = FlyoutBehavior.Disabled;

        Items.Add(new TabBar
        {
            Items =
            {
                new ShellContent
                {
                    Title = Strings.Get("Tab.Today"),
                    Icon = "tab_today.png",
                    Route = "today",
                    ContentTemplate = new DataTemplate(services.GetRequiredService<TodayPage>),
                },
                new ShellContent
                {
                    Title = Strings.Get("Tab.Log"),
                    Icon = "tab_log.png",
                    Route = "log",
                    ContentTemplate = new DataTemplate(services.GetRequiredService<LogPage>),
                },
                new ShellContent
                {
                    Title = Strings.Get("Tab.Stats"),
                    Icon = "tab_stats.png",
                    Route = "stats",
                    ContentTemplate = new DataTemplate(services.GetRequiredService<StatsPage>),
                },
                new ShellContent
                {
                    Title = Strings.Get("Tab.Advisor"),
                    Icon = "tab_advisor.png",
                    Route = "advisor",
                    ContentTemplate = new DataTemplate(services.GetRequiredService<AdvisorPage>),
                },
                new ShellContent
                {
                    Title = Strings.Get("Tab.Settings"),
                    Icon = "tab_settings.png",
                    Route = "settings",
                    ContentTemplate = new DataTemplate(services.GetRequiredService<SettingsPage>),
                },
            },
        });
    }

    /// <summary>
    /// Every tab opens fresh: the page of the tab being left goes back to its top with its sheets closed while it is
    /// still on screen (so the way back shows no jump), and once the switch is done, pages opened on top of it close.
    /// </summary>
    protected override void OnNavigating(ShellNavigatingEventArgs args)
    {
        base.OnNavigating(args);
        if (args.Cancelled || args.Source is not (ShellNavigationSource.ShellSectionChanged or ShellNavigationSource.ShellItemChanged))
            return;
        if (CurrentItem?.CurrentItem is not { } section)
            return;
        _leaving = section;
        if (section.Stack.Count > 1)
            return;
        (CurrentPage as ITabPage)?.OpenFresh();
    }

    protected override void OnNavigated(ShellNavigatedEventArgs args)
    {
        base.OnNavigated(args);
        if (_leaving is not { } left || ReferenceEquals(left, CurrentItem?.CurrentItem))
            return;
        _leaving = null;
        if (left.Stack.Count <= 1)
            return;
        Dispatcher.Dispatch(async () =>
        {
            await left.Navigation.PopToRootAsync(animated: false);
            ((left.CurrentItem as IShellContentController)?.Page as ITabPage)?.OpenFresh();
        });
    }

    /// <summary>
    /// A language change relabels the tabs in place (Spec 009 §3.5); the pages redraw themselves. Rebuilding the whole
    /// shell instead took over a second on the Pixel 10.
    /// </summary>
    public void Relabel()
    {
        var sections = Items[0].Items;
        for (var i = 0; i < sections.Count && i < TitleKeys.Length; i++)
        {
            var title = Strings.Get(TitleKeys[i]);
            sections[i].Title = title;
            foreach (var content in sections[i].Items)
                content.Title = title;
        }
    }
}
