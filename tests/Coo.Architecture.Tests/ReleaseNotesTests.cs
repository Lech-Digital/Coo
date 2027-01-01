using System.Text.RegularExpressions;

namespace Coo.Architecture.Tests;

/// <summary>What the app shows with an update is the text on Google Play (1.19.0).</summary>
public sealed class ReleaseNotesTests
{
    private static readonly string Server = Path.Combine(Repository.Root.FullName, "src/Backend/Coo.Api/ReleaseNotes");

    [Fact]
    public void ServerNotes_EveryFile_IsACopyOfThatReleasesStoreText()
    {
        // Arrange
        var store = Directory.GetFiles(Path.Combine(Repository.Root.FullName, "store-assets/releases"), "*.md").Select(File.ReadAllText).ToList();

        // Act
        var copies = Directory.GetFiles(Server, "*.txt");

        // Assert
        copies.Should().NotBeEmpty();
        foreach (var copy in copies)
        {
            var code = Path.GetFileNameWithoutExtension(copy);
            store.Single(text => text.Split('\n')[0].Contains($"(code {code})", StringComparison.Ordinal)).Should().Be(File.ReadAllText(copy));
        }
    }

    [Fact]
    public void ServerNotes_TheLatestVersionOfferedToPhones_HasThem()
    {
        // Act
        var compose = File.ReadAllText(Path.Combine(Repository.Root.FullName, "deploy/docker-compose.prod.yml"));
        var latest = Regex.Match(compose, "AppUpdates__Latest: \"(\\d+)\"").Groups[1].Value;

        // Assert
        File.Exists(Path.Combine(Server, $"{latest}.txt")).Should().BeTrue("phones are offered version {0}", latest);
    }
}
