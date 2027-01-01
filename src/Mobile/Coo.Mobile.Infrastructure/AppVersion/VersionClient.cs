using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Coo.Mobile.Application.AppVersion;

namespace Coo.Mobile.Infrastructure.AppVersion;

internal sealed class VersionClient(HttpClient http) : IAppVersionApi
{
    public async Task<AppVersionPolicy?> GetAsync(string language, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync(new Uri($"api/app-version?lang={Uri.EscapeDataString(language)}", UriKind.Relative), cancellationToken);
            if (!response.IsSuccessStatusCode)
                return null;
            var info = await response.Content.ReadFromJsonAsync(VersionContext.Default.AppVersionInfo, cancellationToken);
            return info is null ? null : new AppVersionPolicy(
                info.Latest, info.Minimum, info.WhatsNew is { Version: { } version, Text: { } text } ? new VersionNotes(version, text) : null);
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

internal sealed record AppVersionInfo(
    [property: JsonPropertyName("latest")] int Latest,
    [property: JsonPropertyName("minimum")] int Minimum,
    [property: JsonPropertyName("isForced")] bool IsForced,
    [property: JsonPropertyName("whatsNew")] WhatsNewInfo? WhatsNew
);

internal sealed record WhatsNewInfo(
    [property: JsonPropertyName("version")] string? Version,
    [property: JsonPropertyName("text")] string? Text
);

[JsonSerializable(typeof(AppVersionInfo))]
internal sealed partial class VersionContext : JsonSerializerContext;
