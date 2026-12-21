using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Modules.Infrastructure.HostEdge;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Tests.Unit.Modules.Infrastructure.Workspace;

public sealed class SessionRootLeaseStoreFacts : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lease-facts-" + Guid.NewGuid().ToString("N"));

    public SessionRootLeaseStoreFacts() => _ = Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task GrantOnceAsyncIsReadOnlyAndSingleUse()
    {
        var store = new SessionRootLeaseStore(TestEdge.Authority, new FakeTimeProvider());
        var targetFile = Path.Combine(_root, "sample.txt");
        await File.WriteAllTextAsync(targetFile, "hello", TestContext.Current.CancellationToken);

        using (TestEdge.Authority.EnterKernel(new BrainId("owner")))
        {
            await store.GrantOnceAsync("owner", "conv-1", targetFile, TestContext.Current.CancellationToken);
        }

        Assert.True(store.HasActiveLease("owner", "conv-1", targetFile, writeAccess: false));
        Assert.False(store.HasActiveLease("owner", "conv-1", targetFile, writeAccess: true));
        Assert.True(store.TryConsumeOnceLease("owner", "conv-1", targetFile));
        Assert.False(store.HasActiveLease("owner", "conv-1", targetFile, writeAccess: false));
    }

    [Fact]
    public async Task GrantSessionAsyncAllowsReadAndWriteUntilRevoked()
    {
        var store = new SessionRootLeaseStore(TestEdge.Authority, new FakeTimeProvider());

        using (TestEdge.Authority.EnterKernel(new BrainId("owner")))
        {
            await store.GrantSessionAsync("owner", "conv-2", _root, TestContext.Current.CancellationToken);
        }

        var nested = Path.Combine(_root, "sub", "code.cs");
        Assert.True(store.HasActiveLease("owner", "conv-2", nested, writeAccess: true));
        Assert.False(store.HasActiveLease("owner", "other-conv", nested, writeAccess: false));

        using (TestEdge.Authority.EnterKernel(new BrainId("owner")))
        {
            await store.RevokeSessionLeasesAsync("owner", "conv-2", TestContext.Current.CancellationToken);
        }

        Assert.False(store.HasActiveLease("owner", "conv-2", nested, writeAccess: false));
    }

    [Fact]
    public async Task AgentCallerCannotGrantOrRevokeSessionRootLeases()
    {
        var store = new SessionRootLeaseStore(TestEdge.Authority, new FakeTimeProvider());
        var agentCaller = TestEdge.Authority.Agent(new Actor.Person("owner", "owner"), new BrainId("owner"), "conv-3");

        using (TestEdge.Authority.Enter(agentCaller))
        {
            _ = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                store.GrantSessionAsync("owner", "conv-3", _root, TestContext.Current.CancellationToken));
            _ = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                store.GrantOnceAsync("owner", "conv-3", _root, TestContext.Current.CancellationToken));
            _ = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                store.RevokeSessionLeasesAsync("owner", "conv-3", TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task HardDenyPathsAndCustomStateHomeSecretsAreNeverLeaseable()
    {
        var customHome = Path.Combine(_root, "custom-os-home");
        var customSecrets = Path.Combine(customHome, "secrets");
        _ = Directory.CreateDirectory(customSecrets);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:Home"] = customHome })
            .Build();
        var store = new SessionRootLeaseStore(TestEdge.Authority, new FakeTimeProvider(), config);
        var sshDir = Path.Combine(_root, ".ssh");
        _ = Directory.CreateDirectory(sshDir);

        using (TestEdge.Authority.EnterKernel(new BrainId("owner")))
        {
            _ = await Assert.ThrowsAsync<ConfinementDenied>(() =>
                store.GrantSessionAsync("owner", "conv-4", sshDir, TestContext.Current.CancellationToken));
            _ = await Assert.ThrowsAsync<ConfinementDenied>(() =>
                store.GrantSessionAsync("owner", "conv-4", customSecrets, TestContext.Current.CancellationToken));
        }
    }
}
