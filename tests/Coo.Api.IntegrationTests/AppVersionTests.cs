using System.Text.Json;
using Coo.Api.Hosting;
using Microsoft.AspNetCore.Hosting;

namespace Coo.Api.IntegrationTests;

/// <summary>What is new in the latest version, for the app's update window (1.19.0).</summary>
public sealed class AppVersionTests(AuthApi api) : IClassFixture<AuthApi>
{
    [Theory]
    [InlineData("en", "Check for updates, and a quicker Log")]
    [InlineData("pl", "Sprawdzanie aktualizacji i szybszy Dziennik")]
    [InlineData("de-AT", "Nach Updates suchen und ein schnellerer Verlauf")]
    [InlineData("fr", "Recherche de mise à jour et Journal plus rapide")]
    [InlineData("es", "Buscar actualizaciones y un Registro más rápido")]
    [InlineData("it", "Cerca aggiornamenti e un Registro più rapido")]
    [InlineData("nl", "Controleren op updates en een sneller Logboek")]
    [InlineData("sv", "Check for updates, and a quicker Log")]
    [InlineData(null, "Check for updates, and a quicker Log")]
    public void Notes_EachLanguage_IsThatLanguageElseEnglish(string? language, string firstLine)
    {
        // Act
        var notes = ReleaseNotes.For(40, language);

        // Assert
        notes!.Version.Should().Be("1.18.0");
        notes.Text.Split('\n')[0].Should().Be(firstLine);
        notes.Text.Split('\n').Should().HaveCount(4);
        notes.Text.Should().NotContain("<");
    }

    [Fact]
    public async Task AppVersion_AVersionWithoutNotes_StillAnswers()
    {
        // Arrange: the built-in latest, older than the first notes.
        using var client = api.Factory.CreateClient();

        // Act
        using var json = JsonDocument.Parse(await client.GetStringAsync(new Uri("/api/app-version?lang=pl", UriKind.Relative)));

        // Assert
        json.RootElement.GetProperty("latest").GetInt32().Should().Be(25);
        json.RootElement.GetProperty("whatsNew").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task AppVersion_TheLatestHasNotes_SendsThemInTheAskedLanguage()
    {
        // Arrange
        await using var factory = api.Factory.WithWebHostBuilder(host => host.UseSetting("AppUpdates:Latest", "40"));
        using var client = factory.CreateClient();

        // Act
        using var json = JsonDocument.Parse(await client.GetStringAsync(new Uri("/api/app-version?lang=pl", UriKind.Relative)));

        // Assert
        var notes = json.RootElement.GetProperty("whatsNew");
        notes.GetProperty("version").GetString().Should().Be("1.18.0");
        notes.GetProperty("text").GetString().Should().StartWith("Sprawdzanie aktualizacji");
    }
}
