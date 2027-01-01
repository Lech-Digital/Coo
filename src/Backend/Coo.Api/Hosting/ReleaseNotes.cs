using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Coo.Api.Hosting;

/// <summary>What is new in a version, in one language: what the app shows above Update and Later.</summary>
public sealed record VersionNotes(string Version, string Text);

/// <summary>
/// The Play release notes by version code, from <c>ReleaseNotes/&lt;code&gt;.txt</c> inside this assembly. Each file is a
/// copy of <c>store-assets/releases/&lt;version&gt;.md</c> (an architecture test keeps them the same): the image is built
/// from <c>src</c> alone.
/// </summary>
public static partial class ReleaseNotes
{
    private static readonly ConcurrentDictionary<int, string?> Files = new();

    /// <summary>The notes in <paramref name="language"/> ("pl", "pl-PL"), else in English; null when the version has none.</summary>
    public static VersionNotes? For(int versionCode, string? language)
    {
        if (Files.GetOrAdd(versionCode, Read) is not { } file || Title().Match(file) is not { Success: true } title)
            return null;
        var wanted = language is { Length: >= 2 } ? language[..2] : "en";
        var blocks = Block().Matches(file);
        var block = blocks.FirstOrDefault(b => b.Groups["language"].Value.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            ?? blocks.FirstOrDefault(b => b.Groups["language"].Value == "en");
        return block is null ? null : new VersionNotes(title.Groups["version"].Value, block.Groups["text"].Value.Trim());
    }

    private static string? Read(int versionCode)
    {
        using var stream = typeof(ReleaseNotes).Assembly.GetManifestResourceStream($"ReleaseNotes.{versionCode}.txt");
        if (stream is null)
            return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    [GeneratedRegex(@"^# \w+ (?<version>[\d.]+) \(code \d+\)", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Title();

    [GeneratedRegex(@"^<(?<language>[a-z]{2})-(?<region>[A-Z]{2})>\n(?<text>.*?)\n</\k<language>-\k<region>>", RegexOptions.ExplicitCapture | RegexOptions.Multiline | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Block();
}
