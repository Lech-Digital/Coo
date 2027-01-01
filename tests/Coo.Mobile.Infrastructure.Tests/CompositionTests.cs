using Coo.Mobile.Application;
using Coo.Mobile.Application.Auth;
using Coo.Mobile.Application.Sync;
using Microsoft.Extensions.DependencyInjection;

namespace Coo.Mobile.Infrastructure.Tests;

/// <summary>The MAUI host's composition (ruling F5): with only the platform services the host adds, sync resolves.</summary>
public sealed class CompositionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "coo-composition-" + Path.GetRandomFileName());

    public CompositionTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp folder is not a failure.
        }
    }

    [Fact]
    public void Resolve_SyncEngineAndBringEntriesOver_NeedOnlyThePlatformServices()
    {
        // Arrange: the host registers the secret store (SecureStorage) and the clock; nothing else comes from outside.
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new ManualTimeProvider(new DateTimeOffset(2026, 10, 2, 12, 0, 0, TimeSpan.Zero)));
        services.AddSingleton<ISecretStore>(new MemorySecrets());
        services.AddMobileApplication();
        services.AddMobileInfrastructure(Path.Combine(_folder, "coo.db"), "0.11.0", new Uri("https://api.test/"));
        // ValidateOnBuild stays off: the host registers more services (pages, view models) than this test builds.
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = false, ValidateScopes = true });

        // Act
        var engine = provider.GetRequiredService<SyncEngine>();
        var bringOver = provider.GetRequiredService<BringEntriesOver>();
        var api = provider.GetRequiredService<ISyncApi>();
        var consent = provider.GetRequiredService<IConsentApi>();

        // Assert
        engine.Should().NotBeNull();
        bringOver.Should().NotBeNull();
        api.Should().BeSameAs(consent);
        provider.GetRequiredService<ISyncControl>().Should().BeSameAs(engine);
        engine.Dispose();
    }

    [Fact]
    public void Resolve_FamilyUseCases_NeedOnlyThePlatformServices()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new ManualTimeProvider(new DateTimeOffset(2026, 10, 6, 12, 0, 0, TimeSpan.Zero)));
        services.AddSingleton<ISecretStore>(new MemorySecrets());
        services.AddMobileApplication();
        services.AddMobileInfrastructure(Path.Combine(_folder, "coo.db"), "0.12.0", new Uri("https://api.test/"));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = false, ValidateScopes = true });

        // Act
        var families = provider.GetRequiredService<Coo.Mobile.Application.Households.Families>();
        var api = provider.GetRequiredService<Coo.Mobile.Application.Households.IHouseholdApi>();

        // Assert
        families.Should().NotBeNull();
        api.Should().NotBeNull();
    }

    [Fact]
    public async Task AppVersion_NobodySignedIn_StillAsksTheServer()
    {
        // Arrange: a server that answers one request; signed out, the refreshing handler would never have reached it.
        using var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        server.Start();
        var port = ((System.Net.IPEndPoint)server.LocalEndpoint).Port;
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new ManualTimeProvider(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero)));
        services.AddSingleton<ISecretStore>(new MemorySecrets());
        services.AddMobileApplication();
        services.AddMobileInfrastructure(Path.Combine(_folder, "coo.db"), "1.18.0", new Uri($"http://127.0.0.1:{port}/"));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = false, ValidateScopes = true });
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var answering = AnswerOnceAsync(server, """{"latest":39,"minimum":37,"isForced":false,"whatsNew":{"version":"1.17.0","text":"One\n- Two"}}""", limit.Token);

        // Act
        var policy = await provider.GetRequiredService<Coo.Mobile.Application.AppVersion.IAppVersionApi>().GetAsync("pl", limit.Token);

        // Assert
        policy.Should().Be(new Coo.Mobile.Application.AppVersion.AppVersionPolicy(39, 37, new("1.17.0", "One\n- Two")));
        (await answering).Should().StartWith("GET /api/app-version?lang=pl ");
    }

    private static async Task<string> AnswerOnceAsync(System.Net.Sockets.TcpListener server, string json, CancellationToken cancellationToken)
    {
        using var client = await server.AcceptTcpClientAsync(cancellationToken);
        await using var stream = client.GetStream();
        var buffer = new byte[4096];
        var read = await stream.ReadAsync(buffer, cancellationToken);
        var answer = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {json.Length}\r\nConnection: close\r\n\r\n{json}";
        await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(answer), cancellationToken);
        return System.Text.Encoding.ASCII.GetString(buffer, 0, read);
    }
}
