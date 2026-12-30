using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coo.Domain.CareLog;
using Coo.Domain.Households;
using Coo.Mobile.Application.Households;
using Coo.Mobile.Application.Preferences;
using Coo.Mobile.Presentation.Formatting;
using Coo.Mobile.Presentation.Localization;
using Coo.Mobile.Presentation.Theme;

namespace Coo.Mobile.Presentation.Settings;

/// <summary>One "What you log" switch (Spec 009 §3.2). The last visible kind cannot be switched off.</summary>
public sealed record KindToggle(string Code, string Name, bool IsShown, bool CanChange);

/// <summary>What a "What you log" switch was set to.</summary>
public sealed record KindChange(string Code, bool Shown);

/// <summary>The Settings tab (Spec 009 §3). It knows nothing about MAUI.</summary>
public sealed partial class SettingsViewModel(
    IHouseholdStore households, ChangeVolumeUnit changeUnit, SetHiddenKinds setHidden, ThemeController theme,
    LanguageController language, IAboutInfo about, IExternalLauncher launcher, TimeProvider time) : ObservableObject, IDisposable
{
    public const string FeedbackAddress = "andrzej@lechdigital.nl";
    public static readonly Uri PrivacyUrl = new("https://lechdigital.nl/projects/mochi/privacy");

    /// <summary>
    /// The store page "Recommend Mochi" shares. The referrer only tells Play's own install report that the link came from
    /// the app: it is the same for everyone and says nothing about who sent it.
    /// </summary>
    public const string RecommendUrl =
        "https://play.google.com/store/apps/details?id=com.lechdigital.coo&referrer=utm_source%3Dapp%26utm_medium%3Drecommend";

    /// <summary>
    /// Every kind a family can log, the daily four first (owner, 1.13.0: "from feeds and sleep to baths, vitamins and
    /// growth"). A hidden kind leaves "Log something" and the health sheet; its entries stay. Only the daily four count
    /// towards "at least one stays visible".
    /// </summary>
    private static readonly (string Code, string NameKey)[] KindNames =
    [
        ("feeding", "Kind.Feed"), ("diaper", "Kind.Diaper"), ("sleep", "Kind.Sleep"), ("pump", "Kind.Pump"),
        ("solids", "Kind.Solids"), ("bath", "Kind.Bath"), ("tummy", "Kind.Tummy"), ("milestone", "Kind.Milestone"),
        ("growth", "Kind.Growth"), ("medicine", "Settings.KindMedicine"), ("temperature", "Kind.Temperature"),
        ("vaccine", "Kind.Vaccine"), ("visit", "Kind.Visit"),
    ];

    private readonly SemaphoreSlim _kindWrites = new(1, 1);
    private HouseholdSettings? _household;

    [ObservableProperty]
    private string _babyName = "";

    [ObservableProperty]
    private string _babyLine = "";

    [ObservableProperty]
    private IReadOnlyList<KindToggle> _kinds = [];

    [ObservableProperty]
    private bool _isOunces;

    [ObservableProperty]
    private AppearanceMode _mode;

    [ObservableProperty]
    private TimeSpan _quietStart;

    [ObservableProperty]
    private TimeSpan _quietEnd;

    [ObservableProperty]
    private string _languageLabel = "";

    [ObservableProperty]
    private string _versionLine = "";

    [ObservableProperty]
    private string _toast = "";

    public void Dispose() => _kindWrites.Dispose();

    public IReadOnlyList<LanguageOption> Languages => LanguageRule.Options(language.SystemCulture);

    public async Task RefreshAsync()
    {
        _household = (await households.ListHouseholdsAsync(CancellationToken.None)).FirstOrDefault(h => !h.IsDeleted);
        if (_household is null)
            return;
        var babies = await households.ListBabiesAsync(_household.Id, CancellationToken.None);
        if (babies.Count > 0)
        {
            var baby = babies[0];
            BabyName = baby.Name;
            BabyLine = baby.IsBorn
                ? Formats.Age(baby, DateOnly.FromDateTime(time.GetLocalNow().DateTime))
                : Strings.Get("Expecting.Eyebrow");
        }

        var shown = SetHiddenKinds.DailyKinds.Count(k => Today.KindVisibility.IsShown(_household, k));
        IReadOnlyList<KindToggle> kinds = [.. KindNames.Select(k =>
        {
            var isShown = Today.KindVisibility.IsShown(_household, k.Code);
            var daily = SetHiddenKinds.DailyKinds.Contains(k.Code);
            return new KindToggle(k.Code, Strings.Get(k.NameKey), isShown, CanChange: !isShown || !daily || shown > 1);
        })];

        // The same switches raise no change, so the page does not redraw for nothing (owner's finding, Pixel 10).
        if (!Kinds.SequenceEqual(kinds))
            Kinds = kinds;
        IsOunces = _household.VolumeUnit == VolumeUnit.Ounces;
        Mode = theme.Settings.Mode;
        (QuietStart, QuietEnd) = (theme.Settings.QuietHours.Start.ToTimeSpan(), theme.Settings.QuietHours.End.ToTimeSpan());
        LanguageLabel = LanguageRule.Label(language.Preference, language.SystemCulture);
        var (version, commit) = AppVersionText.Parse(about.Informational);
        VersionLine = Strings.Format("Settings.Version", version, commit);
    }

    [RelayCommand]
    private async Task SetUnit(VolumeUnit unit)
    {
        if (_household is null)
            return;
        var result = await changeUnit.ExecuteAsync(_household, unit, CancellationToken.None);
        if (result.IsFailure)
            Toast = Strings.Error(result.Error!.Code);
        await RefreshAsync();
    }

    /// <summary>
    /// A "What you log" switch moved to <see cref="KindChange.Shown"/>. The switch's own value is sent, not the state of
    /// the last render, and changes run one at a time, so a quick off/on flick ends where the switch ends.
    /// </summary>
    [RelayCommand]
    private async Task SetKindShown(KindChange change)
    {
        await _kindWrites.WaitAsync();
        try
        {
            if (_household is null || EntryKindCode.From(change.Code) is not { IsSuccess: true } code)
                return;
            var result = await setHidden.ExecuteAsync(_household, code.Value, hidden: !change.Shown, CancellationToken.None);
            if (result.IsFailure)
                Toast = Strings.Error(result.Error!.Code);
            await RefreshAsync();
        }
        finally
        {
            _kindWrites.Release();
        }
    }

    [RelayCommand]
    private async Task SetMode(AppearanceMode mode)
    {
        await theme.SetAsync(theme.Settings with { Mode = mode, Override = null }, CancellationToken.None);
        Mode = mode;
    }

    [RelayCommand]
    private Task SaveQuietHours() =>
        theme.SetAsync(theme.Settings with { QuietHours = new QuietHours(TimeOnly.FromTimeSpan(QuietStart), TimeOnly.FromTimeSpan(QuietEnd)), Override = null }, CancellationToken.None);

    /// <summary>The host rebuilds its pages when the language in effect changes (LanguageController.Changed).</summary>
    [RelayCommand]
    private Task ChooseLanguage(LanguageOption option) => language.SetAsync(option.Preference, CancellationToken.None);

    [RelayCommand]
    private async Task SendFeedback()
    {
        var (version, commit) = AppVersionText.Parse(about.Informational);
        var body = Strings.Format("Settings.FeedbackBody", version, commit, about.OsVersion);
        if (await launcher.TryComposeEmailAsync(FeedbackAddress, Strings.Get("Settings.FeedbackSubject"), body))
            return;
        await launcher.CopyAsync(FeedbackAddress);
        Toast = Strings.Format("Settings.FeedbackCopied", FeedbackAddress);
    }

    [RelayCommand]
    private Task OpenPrivacy() => launcher.OpenBrowserAsync(PrivacyUrl);

    /// <summary>Android's share sheet with a link to the store page; when it cannot open, the text is copied instead.</summary>
    [RelayCommand]
    private async Task Recommend()
    {
        var text = Strings.Format("Settings.RecommendText", RecommendUrl);
        try
        {
            await launcher.ShareTextAsync(text, Strings.Get("Settings.Recommend"));
        }
#pragma warning disable CA1031 // The share sheet refusing must not break Settings.
        catch (Exception)
#pragma warning restore CA1031
        {
            await launcher.CopyAsync(text);
            Toast = Strings.Get("Settings.RecommendCopied");
        }
    }
}
