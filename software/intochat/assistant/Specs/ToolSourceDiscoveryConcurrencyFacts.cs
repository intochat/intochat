using System.Diagnostics;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Tools;
using IntoChat.Software.Assistant.Internal.Capabilities;
using IntoChat.Software.Assistant.Internal.Context;
using Xunit;

namespace IntoChat.Software.Assistant.Specs;

public sealed class ToolSourceDiscoveryConcurrencyFacts
{
    [Fact]
    public async Task CapabilityRoutingContextProviderFansOutMcpDiscoveryWithBoundedConcurrency()
    {
        var ct = TestContext.Current.CancellationToken;
        const int serverCount = 12;
        const int delayMs = 80;

        var servers = Enumerable.Range(0, serverCount)
            .Select(i => CreateDescriptor($"srv{i:D2}"))
            .ToArray();

        var active = 0;
        var maxActive = 0;
        var mcpProvider = new FakeMcpToolProvider(servers, async (softwareId, token) =>
        {
            var current = Interlocked.Increment(ref active);
            UpdateMax(ref maxActive, current);
            try
            {
                await Task.Delay(delayMs, token);
                return
                [
                    new SoftwareMcpToolInfo(
                        $"mcp_search_{softwareId.Name}",
                        $"Search records on {softwareId.Name}",
                        """{"type":"object","properties":{}}"""),
                ];
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        });

        var routing = new CapabilityRoutingContextProvider(
            new CompositeEmbeddingGenerator(),
            new BrainId("owner"),
            AgentTurnAuthority.OwnerTrusted(),
            signalSink: null,
            contributors: [],
            mcpToolProvider: mcpProvider);

        var sw = Stopwatch.StartNew();
        var selected = await routing.SelectToolsForQueryAsync("search records mcp", ct);
        sw.Stop();

        Assert.NotEmpty(selected);
        Assert.Equal(CapabilityRoutingContextProvider.MaxMcpDiscoveryConcurrency, maxActive);

        // Sequential would take >= 12 * 80 = 960ms; bounded parallel (cap 8) takes ~2 * 80 = ~160ms.
        var sequentialFloorMs = serverCount * delayMs;
        Assert.True(
            sw.ElapsedMilliseconds < sequentialFloorMs * 0.75,
            $"Expected concurrent MCP discovery to beat sequential floor ({sequentialFloorMs}ms), actual {sw.ElapsedMilliseconds}ms.");
    }

    [Fact]
    public async Task CapabilityRoutingContextProviderPreservesFirstWinsDeduplicationUnderOutOfOrderCompletion()
    {
        var ct = TestContext.Current.CancellationToken;
        var servers = new[]
        {
            CreateDescriptor("first"),
            CreateDescriptor("second"),
        };

        var mcpProvider = new FakeMcpToolProvider(servers, async (softwareId, token) =>
        {
            if (softwareId.Name == "first")
            {
                await Task.Delay(120, token);
                return [new SoftwareMcpToolInfo("shared_widget_lookup", "Primary widget lookup", """{"type":"object","properties":{}}""")];
            }

            await Task.Delay(10, token);
            return [new SoftwareMcpToolInfo("shared_widget_lookup", "Secondary duplicate lookup", """{"type":"object","properties":{}}""")];
        });

        var routing = new CapabilityRoutingContextProvider(
            new CompositeEmbeddingGenerator(),
            new BrainId("owner"),
            AgentTurnAuthority.OwnerTrusted(),
            signalSink: null,
            contributors: [],
            mcpToolProvider: mcpProvider);

        var selected = await routing.SelectToolsForQueryAsync("shared widget lookup", ct);
        var matched = Assert.Single(selected, static t => t.Name == "shared_widget_lookup");
        Assert.Equal("Primary widget lookup", matched.Description);
    }

    [Fact]
    public async Task CapabilityRoutingContextProviderSkipsFailingMcpSourcesAndPropagatesCancellation()
    {
        var ct = TestContext.Current.CancellationToken;
        var servers = new[]
        {
            CreateDescriptor("healthy"),
            CreateDescriptor("broken"),
        };

        var mcpProvider = new FakeMcpToolProvider(servers, (softwareId, _) =>
        {
            if (softwareId.Name == "broken")
            {
                throw new InvalidOperationException("MCP server unreachable.");
            }

            return Task.FromResult<IReadOnlyList<SoftwareMcpToolInfo>>(
                [new SoftwareMcpToolInfo("healthy_calendar_query", "Query healthy calendar events", """{"type":"object","properties":{}}""")]);
        });

        var routing = new CapabilityRoutingContextProvider(
            new CompositeEmbeddingGenerator(),
            new BrainId("owner"),
            AgentTurnAuthority.OwnerTrusted(),
            signalSink: null,
            contributors: [],
            mcpToolProvider: mcpProvider);

        var selected = await routing.SelectToolsForQueryAsync("healthy calendar query", ct);
        Assert.Contains(selected, static t => t.Name == "healthy_calendar_query");

        using var cts = new CancellationTokenSource();
        var cancellingProvider = new FakeMcpToolProvider([CreateDescriptor("slow")], async (_, token) =>
        {
            await cts.CancelAsync();
            token.ThrowIfCancellationRequested();
            return [];
        });

        var cancellingRouting = new CapabilityRoutingContextProvider(
            new CompositeEmbeddingGenerator(),
            new BrainId("owner"),
            AgentTurnAuthority.OwnerTrusted(),
            signalSink: null,
            contributors: [],
            mcpToolProvider: cancellingProvider);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => cancellingRouting.SelectToolsForQueryAsync("anything", cts.Token));
    }

    [Fact]
    public async Task CapabilityIndexFansOutMcpDiscoveryConcurrentlyAndPreservesOrderAndFirstWinsDeduplication()
    {
        var ct = TestContext.Current.CancellationToken;
        const int serverCount = 10;
        var servers = Enumerable.Range(0, serverCount)
            .Select(i => CreateDescriptor($"idx{i:D2}"))
            .ToArray();

        var active = 0;
        var maxActive = 0;
        var mcpProvider = new FakeMcpToolProvider(servers, async (softwareId, token) =>
        {
            var current = Interlocked.Increment(ref active);
            UpdateMax(ref maxActive, current);
            try
            {
                // Reverse delay so later servers complete before earlier ones.
                var idx = int.Parse(softwareId.Name["idx".Length..]);
                await Task.Delay((serverCount - idx) * 15, token);
                return
                [
                    new SoftwareMcpToolInfo($"unique_tool_{idx:D2}", $"Tool {idx}", "{}"),
                    new SoftwareMcpToolInfo("colliding_mcp_tool", $"From {softwareId.Name}", "{}"),
                ];
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        });

        var index = new CapabilityIndex(
            new CompositeEmbeddingGenerator(),
            contributors: null,
            mcpToolProvider: mcpProvider,
            neuronProxies: null);

        var all = await index.ListAllAsync(ct);

        Assert.Equal(CapabilityIndex.MaxMcpDiscoveryConcurrency, maxActive);

        var mcpEntries = all.Where(static c => c.Kind == IntoChat.Sdk.AI.Capabilities.CapabilityKind.Mcp).ToArray();
        var uniqueIds = mcpEntries.Where(static c => c.Id.StartsWith("unique_tool_", StringComparison.Ordinal))
            .Select(static c => c.Id)
            .ToArray();
        Assert.Equal(
            Enumerable.Range(0, serverCount).Select(static i => $"unique_tool_{i:D2}").ToArray(),
            uniqueIds);

        var colliding = Assert.Single(mcpEntries, static c => c.Id == "colliding_mcp_tool");
        Assert.Equal("From idx00", colliding.Description);
        Assert.Equal("test/idx00", colliding.SoftwareId);
    }

    private static SoftwareDescriptor CreateDescriptor(string name)
        => new(new SoftwareId("test", name), "1.0.0")
        {
            Title = name,
            Description = $"Test MCP server {name}",
            Mcp = new SoftwareMcp(SoftwareMcpTransport.StreamableHttp, $"https://example.invalid/{name}", []),
        };

    private static void UpdateMax(ref int target, int candidate)
    {
        while (true)
        {
            var current = Volatile.Read(ref target);
            if (candidate <= current)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref target, candidate, current) == current)
            {
                return;
            }
        }
    }

    private sealed class FakeMcpToolProvider(
        IReadOnlyList<SoftwareDescriptor> software,
        Func<SoftwareId, CancellationToken, Task<IReadOnlyList<SoftwareMcpToolInfo>>> listTools) : ISoftwareMcpToolProvider
    {
        public IReadOnlyList<SoftwareDescriptor> ListMcpSoftware() => software;

        public Task<IReadOnlyList<SoftwareMcpToolInfo>> ListToolsAsync(
            SoftwareId softwareId,
            IReadOnlyDictionary<string, string>? authHeaders = null,
            CancellationToken ct = default)
            => listTools(softwareId, ct);

        public Task<SoftwareMcpCallResult> InvokeToolAsync(
            SoftwareId softwareId,
            string toolName,
            string argumentsJson = "{}",
            IReadOnlyDictionary<string, string>? authHeaders = null,
            CancellationToken ct = default)
            => Task.FromResult(new SoftwareMcpCallResult(true, "{}"));
    }
}
