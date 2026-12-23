using IntoChat.Host.Execution;
using IntoChat.Modules.Devices;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.Tests.Unit.Host.Execution;

public sealed class CachedToolEnvironmentProbeFacts
{
    [Fact]
    public async Task ProbeAsyncCachesWithinTtlAndRefreshesAfterExpiryOrInvalidation()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var rootSource = new StubRootSource(["E:\\workspace-a"]);
        var probe = new CachedToolEnvironmentProbe(rootSource, clock);

        var first = await probe.ProbeAsync("owner", TestContext.Current.CancellationToken);
        var second = await probe.ProbeAsync("owner", TestContext.Current.CancellationToken);

        Assert.Equal(1, rootSource.Calls);
        Assert.Same(first, second);
        Assert.Equal(["E:\\workspace-a"], first.ConsentedRoots);
        Assert.False(string.IsNullOrWhiteSpace(first.PreferredShell));

        clock.Advance(TimeSpan.FromSeconds(31));
        var third = await probe.ProbeAsync("owner", TestContext.Current.CancellationToken);

        Assert.Equal(2, rootSource.Calls);
        Assert.NotSame(first, third);

        probe.InvalidateCache("owner");
        _ = await probe.ProbeAsync("owner", TestContext.Current.CancellationToken);

        Assert.Equal(3, rootSource.Calls);
    }

    [Fact]
    public async Task ProbeAsyncDetectsDotnetCliAndPlatformArchitecture()
    {
        var probe = new CachedToolEnvironmentProbe();

        var snapshot = await probe.ProbeAsync("owner", TestContext.Current.CancellationToken);

        Assert.False(string.IsNullOrWhiteSpace(snapshot.OsDescription));
        Assert.False(string.IsNullOrWhiteSpace(snapshot.Architecture));
        Assert.Contains(snapshot.DetectedTools, static tool => string.Equals(tool.Name, "dotnet", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class StubRootSource(string[] roots) : IConsentedFolderRootProvider
    {
        public int Calls { get; private set; }

        public Task<string[]> GetConsentedRootsAsync(string brainId, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(roots);
        }
    }
}
