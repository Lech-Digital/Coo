using Android.Gms.Extensions;
using Coo.Mobile.Application.AppVersion;
using Coo.Mobile.Presentation.Localization;
using Xamarin.Google.Android.Play.Core.AppUpdate;
using Xamarin.Google.Android.Play.Core.AppUpdate.Install;
using Xamarin.Google.Android.Play.Core.AppUpdate.Install.Model;

namespace Coo.Mobile.AppVersion;

/// <summary>
/// Play's in-app updates (Increment 18): a normal release downloads in the background and asks for a restart once it
/// is in; a release with Play priority 4–5, or below the server's minimum version, is the full-screen update. When Play
/// offers nothing but the server knows a newer version, Coo says so itself, once a day. Checked on start and on every
/// return to the app, at most once an hour.
/// </summary>
public sealed class UpdatePrompter(TimeProvider time, IAppVersionApi versions) : IDisposable
{
    private const int RequestCode = 1001;
    private const string StoreUrl = "https://play.google.com/store/apps/details?id=com.lechdigital.coo";
    private static readonly TimeSpan NotesWait = TimeSpan.FromSeconds(3);
    private IAppUpdateManager? _manager;
    private InstallListener? _listener;
    private AppUpdateInfo? _offered;
    private DateTimeOffset _lastChecked = DateTimeOffset.MinValue;
    private bool _flexibleOffered;
    private bool _restartAsked;

    public async Task CheckForUpdatesAsync()
    {
        try
        {
            var info = await PlayInfoAsync();

            // Downloaded while the app was away: ask on every return until it is installed.
            if (info?.InstallStatus() == InstallStatus.Downloaded)
            {
                PromptRestart(info);
                return;
            }

            var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
            if (activity is null)
                return;

            // A full-screen update that was left half-way goes on.
            if (info?.UpdateAvailability() == UpdateAvailability.DeveloperTriggeredUpdateInProgress)
            {
                _manager!.StartUpdateFlowForResult(info, activity, AppUpdateOptions.NewBuilder(AppUpdateType.Immediate).Build(), RequestCode);
                return;
            }

            if (time.GetUtcNow() - _lastChecked < TimeSpan.FromHours(1))
                return;
            _lastChecked = time.GetUtcNow();

            var code = int.TryParse(AppInfo.BuildString, out var parsed) ? parsed : int.MaxValue;
            var server = await versions.GetAsync(Strings.Language, CancellationToken.None);
            var action = UpdatePolicy.Decide(
                code,
                server,
                info?.UpdateAvailability() == UpdateAvailability.UpdateAvailable,
                info?.UpdatePriority() ?? 0,
                info?.IsUpdateTypeAllowed(AppUpdateType.Immediate) ?? false,
                info?.IsUpdateTypeAllowed(AppUpdateType.Flexible) ?? false,
                _flexibleOffered);

            // Immediate and Flexible come only from an update Play offered, so Play answered.
            switch (action)
            {
                case UpdateAction.Immediate:
                    _manager!.StartUpdateFlowForResult(info!, activity, AppUpdateOptions.NewBuilder(AppUpdateType.Immediate).Build(), RequestCode);
                    break;
                case UpdateAction.Flexible:
                    _flexibleOffered = true;
                    _manager!.StartUpdateFlowForResult(info!, activity, AppUpdateOptions.NewBuilder(AppUpdateType.Flexible).Build(), RequestCode);
                    break;
                case UpdateAction.OpenStore:
                    await AskToOpenStoreAsync();
                    break;
                default:
                    await SuggestAsync(code, server, info);
                    break;
            }
        }
#pragma warning disable CA1031 // An update check never breaks the app; the next return tries again.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            System.Diagnostics.Debug.WriteLine($"Update check failed: {ex}");
        }
    }

    /// <summary>"Check for updates" in Settings: asks now, whatever was asked before, and always answers.</summary>
    public async Task CheckNowAsync(Page page)
    {
        var play = PlayInfoAsync();
        var asked = ServerAsync();
        var info = await play;
        var server = await asked;
        var status = info?.InstallStatus();
        var code = int.TryParse(AppInfo.BuildString, out var parsed) ? parsed : int.MaxValue;
        var check = UpdatePolicy.Check(
            code,
            server,
            info is null ? null : info.UpdateAvailability() == UpdateAvailability.UpdateAvailable,
            status is InstallStatus.Pending or InstallStatus.Downloading or InstallStatus.Installing,
            status == InstallStatus.Downloaded);

        switch (check)
        {
            case UpdateCheck.Ready:
                PromptRestart(info);
                break;
            case UpdateCheck.Downloading:
                await Components.CooDialog.AlertAsync(page, Strings.Get("Settings.CheckUpdate"), Strings.Get("Update.Downloading"));
                break;
            case UpdateCheck.InPlay when StartPlayUpdate(info!):
                break;
            case UpdateCheck.InPlay or UpdateCheck.InStore:
                if (await AskToUpdateAsync(page, UpdatePolicy.NotesFor(code, server, OfferedCode(info))))
                    await Launcher.Default.OpenAsync(new Uri(StoreUrl));
                break;
            case UpdateCheck.UpToDate:
                await Components.CooDialog.AlertAsync(page, Strings.Get("Settings.CheckUpdate"), Strings.Get("Update.UpToDate"));
                break;
            default:
                if (await Components.CooDialog.ConfirmAsync(page, Strings.Get("Settings.CheckUpdate"), Strings.Get("Update.CheckFailed"), Strings.Get("Update.OpenPlay"), Strings.Get("Action.Cancel")))
                    await Launcher.Default.OpenAsync(new Uri(StoreUrl));
                break;
        }
    }

    private async Task<AppVersionPolicy?> ServerAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await versions.GetAsync(Strings.Language, cancellationToken);
        }
#pragma warning disable CA1031 // Play's answer still counts.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            System.Diagnostics.Debug.WriteLine($"Server version failed: {ex.GetType().Name}");
            return null;
        }
    }

    /// <summary>Play's own update sheet: in the background when it may, else full screen. False when it cannot be shown.</summary>
    private bool StartPlayUpdate(AppUpdateInfo info)
    {
        if (Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is not { } activity)
            return false;
        var type = info.IsUpdateTypeAllowed(AppUpdateType.Flexible) ? AppUpdateType.Flexible
            : info.IsUpdateTypeAllowed(AppUpdateType.Immediate) ? AppUpdateType.Immediate
            : (int?)null;
        if (type is not { } allowed)
            return false;
        _flexibleOffered = true;
        return _manager!.StartUpdateFlowForResult(info, activity, AppUpdateOptions.NewBuilder(allowed).Build(), RequestCode);
    }

    /// <summary>What Play offers this copy; null when Play cannot say (not installed from Play, no Play services, offline).</summary>
    private async Task<AppUpdateInfo?> PlayInfoAsync()
    {
        try
        {
            var context = Microsoft.Maui.ApplicationModel.Platform.AppContext;
            _manager ??= AppUpdateManagerFactory.Create(context);
            if (_listener is null)
            {
                _listener = new InstallListener(state =>
                {
                    if (state.InstallStatus() == InstallStatus.Downloaded)
                        PromptRestart(_offered);
                });
                _manager.RegisterListener(_listener);
            }

            return _offered = (AppUpdateInfo)await _manager.GetAppUpdateInfo().AsAsync<Java.Lang.Object>();
        }
#pragma warning disable CA1031 // Play's answer is optional: the server's version still counts.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            System.Diagnostics.Debug.WriteLine($"Play update info failed: {ex.GetType().Name}");
            return null;
        }
    }

    /// <summary>
    /// The server knows a newer version and nothing else asked (Play's in-app update lags or is not offered): "a new
    /// version is on Google Play", at most once a day; Update opens the store.
    /// </summary>
    private async Task SuggestAsync(int code, AppVersionPolicy? server, AppUpdateInfo? info)
    {
        const string Key = "update.suggested_at";
        var preferences = Microsoft.Maui.Storage.Preferences.Default;
        var last = preferences.Get(Key, 0L) is var ticks and > 0 ? new DateTimeOffset(ticks, TimeSpan.Zero) : (DateTimeOffset?)null;
        var now = time.GetUtcNow();
        if (!UpdatePolicy.ShouldSuggest(code, server, last, now) || CurrentPage() is not { } page)
            return;
        preferences.Set(Key, now.UtcTicks);
        if (await AskToUpdateAsync(page, UpdatePolicy.NotesFor(code, server, OfferedCode(info))))
            await Launcher.Default.OpenAsync(new Uri(StoreUrl));
    }

    /// <summary>Update or Later, with what is new when that is known, else with the plain sentence.</summary>
    private static Task<bool> AskToUpdateAsync(Page page, VersionNotes? notes) =>
        Components.CooDialog.ConfirmAsync(
            page,
            Strings.Get("Update.Title"),
            notes is null ? Strings.Get("Update.Available") : null,
            Strings.Get("Update.Button"),
            Strings.Get("Update.Later"),
            NotesView(notes));

    private static Components.DialogNotes? NotesView(VersionNotes? notes) =>
        notes is null ? null : new Components.DialogNotes(Strings.Format("Update.WhatsNew", notes.Version), notes.Text);

    /// <summary>The version Play has for this phone; null when it offers none.</summary>
    private static int? OfferedCode(AppUpdateInfo? info) =>
        info?.UpdateAvailability() == UpdateAvailability.UpdateAvailable || info?.InstallStatus() == InstallStatus.Downloaded
            ? info.AvailableVersionCode()
            : null;

    public void Dispose()
    {
        if (_listener is not null)
            _manager?.UnregisterListener(_listener);
        _listener?.Dispose();
        _listener = null;
    }

    private static Page? CurrentPage() =>
        Microsoft.Maui.Controls.Application.Current?.Windows is { Count: > 0 } windows ? windows[0].Page : null;

    /// <summary>The download is in: what is new in it, if the server says so soon, and Restart or Later.</summary>
    private void PromptRestart(AppUpdateInfo? info)
    {
        if (_restartAsked)
            return;
        _restartAsked = true;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            using var soon = new CancellationTokenSource(NotesWait);
            var code = int.TryParse(AppInfo.BuildString, out var parsed) ? parsed : int.MaxValue;
            var notes = UpdatePolicy.NotesFor(code, await ServerAsync(soon.Token), info?.AvailableVersionCode());
            var page = CurrentPage();
            if (page is null)
            {
                _restartAsked = false;
                return;
            }

            var restart = await Components.CooDialog.ConfirmAsync(
                page, Strings.Get("Update.Title"), Strings.Get("Update.Downloaded"), Strings.Get("Update.Restart"), Strings.Get("Update.Later"), NotesView(notes));
            _restartAsked = false;
            if (restart)
                _manager?.CompleteUpdate();
        });
    }

    private static async Task AskToOpenStoreAsync()
    {
        var page = CurrentPage();
        if (page is null)
            return;
        await Components.CooDialog.AlertAsync(page, Strings.Get("Update.Title"), Strings.Get("Update.Forced"), Strings.Get("Update.Button"));
        await Launcher.Default.OpenAsync(new Uri(StoreUrl));
    }

    private sealed class InstallListener(Action<InstallState> onState) : Java.Lang.Object, IInstallStateUpdatedListener
    {
        public void OnStateUpdate(InstallState? state)
        {
            if (state is not null)
                onState(state);
        }
    }
}
