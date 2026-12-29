using DigitalBrain;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using IntoChat.Software;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Testing;

public sealed class SoftwareTestHarnessFacts
{
    public sealed record SamplePingSignal(string Text) : Signal;

    public sealed class SampleSoftware : ISoftware
    {
        public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("test", "sample"), "1.0.0")
        {
            Title = "Sample Test Software",
            Description = "Minimal ISoftware used to verify SoftwareTestHarness<T>.",
        };
    }

    [Fact]
    public async Task InMemoryModeRunsSoftwareRecordsSignalsAndManagesCallerAndSecrets()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<SampleSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        Assert.Equal(SoftwareRuntimeMode.InMemory, harness.Mode);
        Assert.Equal(new BrainId("alice"), harness.CallerContext.Brain);

        using (harness.AsPerson("bob", "bob-brain"))
        {
            Assert.Equal(new BrainId("bob-brain"), harness.CallerContext.Brain);
            Assert.Equal("bob", harness.CallerContext.Current.Actor.ResolvePerson()?.Principal);
        }

        var secretRef = await harness.Secrets.SetAsync("api-key", "API Key", "secret-123", ct);
        Assert.Equal("secret://api-key", secretRef);
        Assert.Equal("secret://api-key", await harness.Secrets.FindAsync("api-key", ct));
        Assert.True(harness.Secrets.TryGetPlaintext("api-key", out var plaintext));
        Assert.Equal("secret-123", plaintext);

        await harness.Brain.SendAsync(new SamplePingSignal("hello"), ct);
        var emitted = harness.EmittedSignals<SamplePingSignal>();
        var ping = Assert.Single(emitted);
        Assert.Equal("hello", ping.Text);
    }

    [Fact]
    public async Task OrleansTestClusterModeBootsAndCreatesBrain()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<SampleSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "alice",
            ct: ct);

        Assert.Equal(SoftwareRuntimeMode.OrleansTestCluster, harness.Mode);
        Assert.NotNull(harness.Brain);
        Assert.Equal(new BrainId("alice"), harness.Brain.Id);
    }
}
