using Coo.Domain.Common;
using Coo.Domain.Households;
using Coo.Mobile.Application.Auth;
using Coo.Mobile.Application.Households;
using Coo.Mobile.Application.Preferences;

namespace Coo.Mobile.Application.Billing;

/// <summary>
/// Whether a button that leads to Premium may promise the free trial: Play gives it once per account, so only Play knows.
/// Asked once per app run; not known (offline) is "no", and is asked again the next time.
/// </summary>
public sealed class PremiumInvite(IBillingService billing)
{
    private Task<IReadOnlyList<PremiumOffer>>? _asking;

    public async Task<bool> HasTrialAsync()
    {
        var asking = _asking ??= billing.GetOffersAsync(CancellationToken.None);
        try
        {
            var offers = await asking;
            if (offers.Count == 0)
                _asking = null;
            return offers.Any(o => o.HasFreeTrial);
        }
#pragma warning disable CA1031 // Only a button's words depend on it.
        catch (Exception)
#pragma warning restore CA1031
        {
            _asking = null;
            return false;
        }
    }
}

/// <summary>What this phone remembers about the one Premium card on Today.</summary>
/// <param name="Since">When Today first counted: the card waits a week from here.</param>
/// <param name="Shown">When the card first showed; it stays for that day only.</param>
/// <param name="Closed">"Not now", or opened: it never comes back.</param>
public sealed record PremiumCardState(DateTimeOffset? Since, DateTimeOffset? Shown, bool Closed)
{
    public static PremiumCardState None { get; } = new(null, null, false);
}

/// <summary>
/// The one time Today mentions Premium by itself: a card, never a dialog, after a week, on a day the parent is logging,
/// outside quiet hours, never while a timer runs. It shows for one day and never again.
/// </summary>
public sealed class PremiumCard(IBillingService billing, IDevicePreferences preferences, Account account, IFamilyStore families)
{
    public static readonly TimeSpan After = TimeSpan.FromDays(7);
    public const int EntriesToday = 3;

    /// <param name="now">The phone's local time: quiet hours and "that day" are local.</param>
    public async Task<bool> ShouldShowAsync(HouseholdId household, DateTimeOffset now, int entriesToday, bool timerRuns, CancellationToken cancellationToken)
    {
        var state = await preferences.GetPremiumCardAsync(cancellationToken);
        if (state.Closed || billing.IsPremiumCached)
            return false;
        if (state.Since is not { } since)
        {
            await preferences.SetPremiumCardAsync(state with { Since = now }, cancellationToken);
            return false;
        }

        if (state.Shown is { } shown && shown.ToOffset(now.Offset).Date != now.Date)
            return false;
        if (now - since < After || entriesToday < EntriesToday || timerRuns)
            return false;
        var appearance = await preferences.GetAppearanceAsync(cancellationToken);
        if (appearance.QuietHours.Contains(TimeOnly.FromDateTime(now.DateTime)) || !await MayBuyAsync(household, cancellationToken))
            return false;

        if (state.Shown is null)
            await preferences.SetPremiumCardAsync(state with { Shown = now }, cancellationToken);
        return true;
    }

    /// <summary>"Not now", or the card was opened.</summary>
    public async Task CloseAsync(CancellationToken cancellationToken) =>
        await preferences.SetPremiumCardAsync(await preferences.GetPremiumCardAsync(cancellationToken) with { Closed = true }, cancellationToken);

    /// <summary>Only an Owner or Parent buys for the family (ADR 0004 §4.1); a nanny is not asked to.</summary>
    private async Task<bool> MayBuyAsync(HouseholdId household, CancellationToken cancellationToken)
    {
        var profile = account.State switch { SignedIn s => s.Profile, JoinPending j => j.Profile, _ => null };
        if (profile is null)
            return true;
        var memberships = await families.ListAsync(profile.UserId, cancellationToken);
        return memberships?.FirstOrDefault(m => m.Household == household) is not { Role: Role.Caregiver or Role.Viewer };
    }
}
