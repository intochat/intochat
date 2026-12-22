using DigitalBrain;
using IntoChat.Access;
using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Testing;
using IntoChat.Boot.Contracts;
using IntoChat.Host.Execution;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Infrastructure.HostEdge;
using IntoChat.Modules.Infrastructure.Workspace;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.Tests.Unit.Modules.Infrastructure.Workspace;

public sealed class ChallengerSecurityAndFsProbesFacts : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "challenger-sec-" + Guid.NewGuid().ToString("N"));

    public ChallengerSecurityAndFsProbesFacts() => _ = Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task SessionRootLeaseStore_RejectsMissingCallerWhenEdgeAuthorityProvided()
    {
        var store = new SessionRootLeaseStore(TestEdge.Authority, new FakeTimeProvider());

        _ = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.GrantSessionAsync("owner", "conv-missing", _root, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SessionRootLeaseStore_BlocksWindowsSystem32AndStateHomeSecrets()
    {
        var store = new SessionRootLeaseStore(TestEdge.Authority, new FakeTimeProvider());
        var sys32 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32");
        var userSecrets = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".digitalbrain", "secrets");

        using (TestEdge.Authority.EnterKernel(new BrainId("owner")))
        {
            _ = await Assert.ThrowsAsync<ConfinementDenied>(() =>
                store.GrantSessionAsync("owner", "conv-sys", sys32, TestContext.Current.CancellationToken));
            _ = await Assert.ThrowsAsync<ConfinementDenied>(() =>
                store.GrantSessionAsync("owner", "conv-sec", userSecrets, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task FsGlob_DoesNotEscapeViaDirectoryJunctionToOutsideFolder()
    {
        var outsideDir = Path.Combine(_root, "outside-secret");
        var allowedDir = Path.Combine(_root, "allowed");
        _ = Directory.CreateDirectory(outsideDir);
        _ = Directory.CreateDirectory(allowedDir);
        await File.WriteAllTextAsync(Path.Combine(outsideDir, "token.txt"), "secret-value", TestContext.Current.CancellationToken);
        var junction = Path.Combine(allowedDir, "docs-link");
        if (!TryCreateJunction(junction, outsideDir))
        {
            return;
        }

        var os = CreateHost(allowedDir);
        await using var host = os;
        using var scope = os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), new BrainId("owner"), "conv-junc"));
        var fs = os.Get<IWorkspaceFs>(new NeuronId(new BrainId("owner"), "fs", IWorkspaceFs.DefaultKey));

        var files = await fs.Glob("**/*.txt", cancellationToken: TestContext.Current.CancellationToken);
        Assert.DoesNotContain(files, f => f.Contains("token.txt", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task FsRead_HandlesEmptyFileAndElfBinaryAndUtf16Text()
    {
        var os = CreateHost(_root);
        await using var host = os;
        using var scope = os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), new BrainId("owner"), "conv-read"));
        var fs = os.Get<IWorkspaceFs>(new NeuronId(new BrainId("owner"), "fs", IWorkspaceFs.DefaultKey));

        var emptyPath = Path.Combine(_root, "empty.txt");
        await File.WriteAllTextAsync(emptyPath, string.Empty, TestContext.Current.CancellationToken);
        var emptyRead = await fs.Read(emptyPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(emptyRead.IsBinary);
        Assert.Equal(string.Empty, emptyRead.Content);

        var elfPath = Path.Combine(_root, "tool.elf");
        await File.WriteAllBytesAsync(elfPath, [0x7F, 0x45, 0x4C, 0x46, 0x02, 0x01], TestContext.Current.CancellationToken);
        var elfRead = await fs.Read(elfPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(elfRead.IsBinary);
        Assert.Contains("ELF", elfRead.HeaderSummary, StringComparison.Ordinal);

        var utf16Path = Path.Combine(_root, "unicode.txt");
        await File.WriteAllTextAsync(utf16Path, "hello utf16", System.Text.Encoding.Unicode, TestContext.Current.CancellationToken);
        var utf16Read = await fs.Read(utf16Path, encoding: "utf-16", cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(utf16Read.IsBinary);
        Assert.Equal("hello utf16", utf16Read.Content);
    }

    [Fact]
    public void LivePathEnvironmentRefresher_AndScrub_DropsSecretsRegardlessOfOrdering()
    {
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["PATH"] = _root,
            ["IntoChatOS__MasterKey"] = "master",
            ["OPENAI_API_KEY"] = "key",
            ["GITHUB_TOKEN"] = "tok",
            ["APP_SECRET"] = "sec",
        };

        ChildEnvironmentPolicy.Scrub(env!);
        LivePathEnvironmentRefresher.RefreshChildPath(env);

        Assert.True(env.ContainsKey("PATH"));
        Assert.False(env.ContainsKey("IntoChatOS__MasterKey"));
        Assert.False(env.ContainsKey("OPENAI_API_KEY"));
        Assert.False(env.ContainsKey("GITHUB_TOKEN"));
        Assert.False(env.ContainsKey("APP_SECRET"));
    }

    private static TestHost CreateHost(params string[] roots)
    {
        var services = new ServiceCollection();
        HostEdgeHosting.ConfigureServices(services, new ConfigurationBuilder().Build());
        _ = services.AddSingleton<IConsentedFolderRootProvider>(new FixedRootsProvider(roots));
        return TestHost.Local(options => options.Services = services.BuildServiceProvider()).Register(typeof(IntoChat.Modules.Infrastructure.InfrastructureModule).Assembly);
    }

    private static bool TryCreateJunction(string linkPath, string targetPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{linkPath}\" \"{targetPath}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        });
        _ = proc?.WaitForExit(5000);
        return proc?.ExitCode == 0 && Directory.Exists(linkPath);
    }

    private sealed class FixedRootsProvider(string[] roots) : IConsentedFolderRootProvider
    {
        public Task<string[]> GetConsentedRootsAsync(string brainId, CancellationToken cancellationToken = default)
            => Task.FromResult(roots);
    }
}
