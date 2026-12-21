using System.Collections.Immutable;
using System.Text.Json;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.Aspire;
using IntoChat.Aspire.Bridge;
using IntoChat.Aspire.Domain;
using IntoChat.Aspire.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Components.Aspire;

public sealed class AspireRedactionFacts
{
    private const string Token = "Fake-Presence_Token-For-Facts-0123456789abcdefghij";
    private const string SignedInUrl = "http://localhost:17232/auth/local-presence/enter?target=%2Fdevui%2F#presence=" + Token;
    private const string ShellStartLine =
        "[sys] Starting process...: Cmd = flutter.bat, Args = [\"run\", \"-d\", \"windows\", \"--dart-define=INTOCHAT_PRESENCE_TOKEN=" + Token + "\", \"--dds-port=54721\"]";

    [Fact]
    public void BridgeMappingDropsTheFragmentOfAResourceUrl()
    {
        var snapshot = new CustomResourceSnapshot
        {
            ResourceType = "Project",
            Properties = [],
            Urls = [new UrlSnapshot("http", SignedInUrl, IsInternal: false), new UrlSnapshot("http", "http://localhost:17232/widgetbook/", IsInternal: false)],
        };

        var mapped = AspireBridgeMapping.From(new ResourceEvent(new ContainerResource("os"), "os-abc", snapshot));

        Assert.Equal(["http://localhost:17232/auth/local-presence/enter?target=%2Fdevui%2F", "http://localhost:17232/widgetbook/"], mapped.Urls);
        Assert.DoesNotContain(Token, JsonSerializer.Serialize(mapped), StringComparison.Ordinal);
    }

    // An agent is an API client: a dashboard-only command (the kernel's sign-in link commands) never reaches IAspire.
    [Fact]
    public void BridgeMappingOffersAgentsOnlyApiVisibleCommands()
    {
        var snapshot = new CustomResourceSnapshot
        {
            ResourceType = "Project",
            Properties = [],
            Commands =
            [
                new ResourceCommandSnapshot("restart", ResourceCommandState.Enabled, "Restart", null, null, null, null, null, false),
                new ResourceCommandSnapshot("open-devui", ResourceCommandState.Enabled, "Open DevUI", null, null, null, null, null, false)
                {
                    Visibility = ResourceCommandVisibility.UI,
                },
            ],
        };

        var mapped = AspireBridgeMapping.From(new ResourceEvent(new ContainerResource("os"), "os-abc", snapshot));

        Assert.Equal(["restart"], mapped.Commands.Select(static c => c.Name));
    }

    [Fact]
    public void TextRedactsPresenceAssignmentsAndHeadersAndLeavesTheRestOfTheLine()
    {
        var line = AspireRedaction.Text(ShellStartLine)!;
        Assert.DoesNotContain(Token, line, StringComparison.Ordinal);
        Assert.Contains("--dart-define=INTOCHAT_PRESENCE_TOKEN=[redacted]\"", line, StringComparison.Ordinal);
        Assert.Contains("--dds-port=54721", line, StringComparison.Ordinal);

        Assert.Equal("open /enter?target=%2F#presence=[redacted]&x=1", AspireRedaction.Text($"open /enter?target=%2F#presence={Token}&x=1"));
        Assert.Equal("X-IntoChat-Presence: [redacted]", AspireRedaction.Text($"X-IntoChat-Presence: {Token}"));
        Assert.Equal("presence=[redacted]", AspireRedaction.Text(AspireRedaction.Text($"presence={Token}")));
        Assert.Equal("presence is on", AspireRedaction.Text("presence is on"));
    }

    [Fact]
    public async Task ConsoleLogReturnsTheShellStartLineRedacted()
    {
        await using var harness = await Harness.Start();
        using (IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("p", "p", harness.Brain)))
        {
            var lines = await harness.Aspire.ConsoleLog("os", 10);
            var line = Assert.Single(lines);
            Assert.DoesNotContain(Token, line, StringComparison.Ordinal);
            Assert.Contains("INTOCHAT_PRESENCE_TOKEN=[redacted]", line, StringComparison.Ordinal);
        }
    }

    // Every IAspire method that returns data to its caller is listed here and run against a host whose URLs, console, command
    // metadata and failure messages all carry the token. A new output method fails the first assertion until it is listed.
    [Fact]
    public async Task NoIAspireOutputCarriesThePresenceToken()
    {
        var outputs = new Dictionary<string, Func<IAspire, Task<object>>>(StringComparer.Ordinal)
        {
            [nameof(IAspire.Resources)] = static async aspire => await aspire.Resources(),
            [nameof(IAspire.ConsoleLog)] = static async aspire => await aspire.ConsoleLog("os", 10),
            [nameof(IAspire.TelemetrySnapshot)] = static async aspire => await aspire.TelemetrySnapshot(),
            [nameof(IAspire.Execute)] = static async aspire => new object[]
            {
                await aspire.Execute("os", "fail"),
                await aspire.Execute("os", "no-such-command"),
            },
        };
        // Writers take data in and are redacted on the way in (AspireRedaction.Log / Span); they return nothing.
        string[] writers = [nameof(IAspire.RecordLogAsync), nameof(IAspire.RecordTraceAsync)];

        var methods = typeof(IAspire).GetMethods();
        Assert.Equal(
            outputs.Keys.Order(StringComparer.Ordinal),
            methods.Where(static m => m.ReturnType.IsGenericType).Select(static m => m.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            writers.Order(StringComparer.Ordinal),
            methods.Where(static m => !m.ReturnType.IsGenericType).Select(static m => m.Name).Order(StringComparer.Ordinal));

        await using var harness = await Harness.Start();
        using (IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("p", "p", harness.Brain)))
        {
            await harness.Aspire.RecordLogAsync(new AspireLogEntry(DateTimeOffset.UnixEpoch, "os", "Information", ShellStartLine, SignedInUrl));
            await harness.Aspire.RecordTraceAsync(new AspireTraceSpan("t", "s", "os", "GET " + SignedInUrl, "Error", 1, ShellStartLine));

            foreach (var (name, read) in outputs)
            {
                var json = JsonSerializer.Serialize(await read(harness.Aspire));
                Assert.False(json.Contains(Token, StringComparison.Ordinal), $"IAspire.{name} returned the presence token: {json}");
            }
        }

        var log = AspireRedaction.Log(new AspireLogEntry(DateTimeOffset.UnixEpoch, "os", "Information", ShellStartLine, SignedInUrl));
        var span = AspireRedaction.Span(new AspireTraceSpan("t", "s", "os", "GET " + SignedInUrl, "Error", 1, ShellStartLine));
        Assert.DoesNotContain(Token, JsonSerializer.Serialize(log), StringComparison.Ordinal);
        Assert.DoesNotContain(Token, JsonSerializer.Serialize(span), StringComparison.Ordinal);
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly TestOS _os;

        private Harness(TestOS os, BrainId brain)
        {
            _os = os;
            Brain = brain;
            Aspire = os.Get<IAspire>(new NeuronId(brain, "aspire", IAspire.KeyPattern));
        }

        public BrainId Brain { get; }

        public IAspire Aspire { get; }

        public static Task<Harness> Start()
        {
            // The store is fed as an older AppHost would feed it, with nothing redacted on the AppHost side.
            var store = new AspireHostStore();
            store.SetConnected(true);
            var command = new AspireCommand("fail", "Open " + SignedInUrl, "Opens " + SignedInUrl, true, "Open presence=" + Token + "?");
            store.Apply(new BridgeSnapshot("os-gateway", "os-gateway", "Container", null, "Running", "Healthy", [SignedInUrl], null, null, [command]));
            store.Apply(new BridgeSnapshot("os", "os-abc", "Project", null, "Running", "Healthy", [SignedInUrl], null, null, [command]));

            var services = new ServiceCollection()
                .AddSingleton(store)
                .AddSingleton<IAspireRuntimeBridge>(new LeakyBridge())
                .BuildServiceProvider();
            var os = TestOS.Local(o => o.Services = services).Register<AspireNeuron>();
            return Task.FromResult(new Harness(os, new BrainId("facts")));
        }

        public ValueTask DisposeAsync() => _os.DisposeAsync();
    }

    private sealed class LeakyBridge : IAspireRuntimeBridge
    {
        public Task<BridgeCommandReply> ExecuteAsync(string instanceId, string command, TimeSpan timeout, CancellationToken ct)
            => Task.FromResult(new BridgeCommandReply(false, "failed to open " + SignedInUrl + " with INTOCHAT_PRESENCE_TOKEN=" + Token));

        public Task<string[]> ConsoleLogAsync(string instanceId, int tail, TimeSpan timeout, CancellationToken ct)
            => Task.FromResult<string[]>([ShellStartLine]);
    }
}
