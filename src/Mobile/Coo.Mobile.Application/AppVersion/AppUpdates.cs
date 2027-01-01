namespace Coo.Mobile.Application.AppVersion;

/// <summary>
/// The server's word on versions (<c>/api/app-version</c>): below <see cref="Minimum"/> the app must update; below
/// <see cref="Latest"/> it is asked to. <see cref="WhatsNew"/> is about <see cref="Latest"/>, when the server has it.
/// </summary>
public sealed record AppVersionPolicy(int Latest, int Minimum, VersionNotes? WhatsNew = null);

/// <summary>The release notes of a version ("1.18.0"), in the language they were asked for.</summary>
public sealed record VersionNotes(string Version, string Text);

public interface IAppVersionApi
{
    /// <summary>Null when the server cannot be asked. <paramref name="language"/> ("pl") is for the release notes.</summary>
    Task<AppVersionPolicy?> GetAsync(string language, CancellationToken cancellationToken);
}

public enum UpdateAction
{
    None,

    /// <summary>Downloads in the background while the app is used; a restart installs it.</summary>
    Flexible,

    /// <summary>Play's full-screen update, which the app cannot be used past.</summary>
    Immediate,

    /// <summary>Play has no in-app update to offer (not installed from Play, or not rolled out yet) but the server
    /// requires one: the app sends the user to the store.</summary>
    OpenStore,
}

/// <summary>The answer to "Check for updates" in Settings.</summary>
public enum UpdateCheck
{
    /// <summary>Neither Play nor the server answered.</summary>
    Unknown,
    UpToDate,

    /// <summary>Play offers it inside the app.</summary>
    InPlay,

    /// <summary>The server knows a newer version that Play does not offer inside the app: the store page has it.</summary>
    InStore,
    Downloading,

    /// <summary>Downloaded; a restart installs it.</summary>
    Ready,
}

/// <summary>When to update, from what Play offers, its priority (0–5, set per release) and the server's minimum.</summary>
public static class UpdatePolicy
{
    /// <summary>Play's update priority from which an update is immediate.</summary>
    public const int ImmediatePriority = 4;

    /// <summary>How often a newer version is suggested, when nothing else asks for it.</summary>
    public static readonly TimeSpan SuggestEvery = TimeSpan.FromDays(1);

    public static UpdateAction Decide(
        int versionCode, AppVersionPolicy? server, bool playOffersUpdate, int playPriority, bool immediateAllowed, bool flexibleAllowed, bool flexibleOfferedThisSession)
    {
        var required = server is { } s && versionCode < s.Minimum;
        if (playOffersUpdate)
        {
            if ((required || playPriority >= ImmediatePriority) && immediateAllowed)
                return UpdateAction.Immediate;
            if (flexibleAllowed && !flexibleOfferedThisSession)
                return UpdateAction.Flexible;
            return required && !immediateAllowed && !flexibleAllowed ? UpdateAction.OpenStore : UpdateAction.None;
        }

        return required ? UpdateAction.OpenStore : UpdateAction.None;
    }

    /// <summary>What to tell a parent who asked. <paramref name="playOffersUpdate"/> is null when Play did not answer.</summary>
    public static UpdateCheck Check(int versionCode, AppVersionPolicy? server, bool? playOffersUpdate, bool downloading, bool downloaded)
    {
        if (downloaded)
            return UpdateCheck.Ready;
        if (downloading)
            return UpdateCheck.Downloading;
        if (playOffersUpdate == true)
            return UpdateCheck.InPlay;
        if (server is { } s && versionCode < Math.Max(s.Latest, s.Minimum))
            return UpdateCheck.InStore;
        return playOffersUpdate is null && server is null ? UpdateCheck.Unknown : UpdateCheck.UpToDate;
    }

    /// <summary>
    /// The notes to show with an update, or null. Play can offer a release before the server's latest is raised to it;
    /// the notes are then about an older version, and are left out. <paramref name="playVersionCode"/> is null when Play
    /// offers nothing.
    /// </summary>
    public static VersionNotes? NotesFor(int versionCode, AppVersionPolicy? server, int? playVersionCode) =>
        server is { WhatsNew: { Text.Length: > 0 } notes } && versionCode < server.Latest && (playVersionCode ?? server.Latest) == server.Latest
            ? notes
            : null;

    /// <summary>
    /// When <see cref="Decide"/> asks nothing but the server knows a newer version: "a new version is ready", once a day.
    /// Play's in-app update can lag a release by hours, or not come at all (another track, a copy not from Play); a
    /// phone on 1.0.0 heard nothing of 1.8.0 (owner's finding, 2026-10-27).
    /// </summary>
    public static bool ShouldSuggest(int versionCode, AppVersionPolicy? server, DateTimeOffset? lastSuggested, DateTimeOffset now) =>
        server is { } s
        && versionCode < s.Latest
        && (lastSuggested is not { } last || now - last >= SuggestEvery || now < last);
}

/// <summary>
/// When to ask for a Play review: never in the first week, never at night, only after a log was saved (a moment that
/// went right, not one of worry), and rarely. Play also limits how often its dialog really shows.
/// </summary>
public static class ReviewPolicy
{
    public static readonly TimeSpan FirstWeek = TimeSpan.FromDays(7);
    public static readonly TimeSpan BetweenAsks = TimeSpan.FromDays(90);
    public const int MinimumEntries = 40;
    public const int MostAsks = 3;

    public static bool ShouldAsk(DateTimeOffset firstUse, DateTimeOffset now, int entries, DateTimeOffset? lastAsked, int asked, bool isQuietHours) =>
        !isQuietHours
        && now - firstUse >= FirstWeek
        && entries >= MinimumEntries
        && asked < MostAsks
        && (lastAsked is not { } last || now - last >= BetweenAsks);
}
