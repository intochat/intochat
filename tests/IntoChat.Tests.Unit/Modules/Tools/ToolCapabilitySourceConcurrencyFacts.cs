using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Tools;
using IntoChat.Tools;

namespace IntoChat.Tools.Tests.Unit;

public sealed class ToolCapabilitySourceConcurrencyFacts
{
    [Fact]
    public async Task ReadFansOutContractListsAndToolRpcsConcurrentlyWithBoundedCap()
    {
        var ct = TestContext.Current.CancellationToken;
        const int instanceCount = 12;
        const int listDelayMs = 60;
        const int toolsDelayMs = 80;

        var types = new[]
        {
            new BrainType(typeof(IMcpToolConnection).FullName!, "mcp.a", TypeKind.Neuron, "test", "MCP A", [], []),
            new BrainType(typeof(IMcpToolConnection).FullName!, "mcp.b", TypeKind.Neuron, "test", "MCP B", [], []),
        };

        var instancesByAlias = new Dictionary<string, BrainInstance[]>(StringComparer.Ordinal)
        {
            ["mcp.a"] = Enumerable.Range(0, instanceCount / 2)
                .Select(i => new BrainInstance("mcp.a", $"b1/mcp/a{i:D2}", DateTimeOffset.UnixEpoch, null))
                .ToArray(),
            ["mcp.b"] = Enumerable.Range(instanceCount / 2, instanceCount / 2)
                .Select(i => new BrainInstance("mcp.b", $"b1/mcp/b{i:D2}", DateTimeOffset.UnixEpoch, null))
                .ToArray(),
        };

        var listActive = 0;
        var maxListActive = 0;
        var toolsActive = 0;
        var maxToolsActive = 0;

        var observer = new FakeBrainObserver(types, async (alias, token) =>
        {
            var current = Interlocked.Increment(ref listActive);
            UpdateMax(ref maxListActive, current);
            try
            {
                await Task.Delay(listDelayMs, token);
                return instancesByAlias[alias];
            }
            finally
            {
                Interlocked.Decrement(ref listActive);
            }
        });

        var source = new ToolCapabilitySource(observer, (_, id) => new FakeToolSource(async token =>
        {
            var current = Interlocked.Increment(ref toolsActive);
            UpdateMax(ref maxToolsActive, current);
            try
            {
                await Task.Delay(toolsDelayMs, token);
                return new ToolSet(
                    id.Key,
                    [new ToolDescriptor($"tool_{id.Key}", id.Key, "desc", "{}", false)]);
            }
            finally
            {
                Interlocked.Decrement(ref toolsActive);
            }
        }));

        using var scope = OrleansCallerAmbient.Instance.Enter(new Caller(new Actor.Kernel(), new BrainId("b1")));
        var sw = Stopwatch.StartNew();
        var capabilities = await source.Read("b1", ct);
        sw.Stop();

        Assert.Equal(instanceCount, capabilities.Count);
        Assert.Equal(2, maxListActive);
        Assert.Equal(ToolCapabilitySource.MaxConcurrency, maxToolsActive);

        // Sequential would take at least 2 * 60 + 12 * 80 = 1080ms.
        // Parallel with cap 8 takes roughly 60ms + 2 * 80ms = ~220ms.
        var sequentialFloorMs = (types.Length * listDelayMs) + (instanceCount * toolsDelayMs);
        Assert.True(
            sw.ElapsedMilliseconds < sequentialFloorMs * 0.75,
            $"Expected concurrent fan-out to beat sequential floor ({sequentialFloorMs}ms), actual {sw.ElapsedMilliseconds}ms.");
    }

    [Fact]
    public async Task ReadPreservesDeterministicPositionalOrderWhenSlowerSourcesFinishLast()
    {
        var ct = TestContext.Current.CancellationToken;
        var types = new[]
        {
            new BrainType(typeof(IMcpToolConnection).FullName!, "mcp", TypeKind.Neuron, "test", "MCP", [], []),
        };

        var instances = new[]
        {
            new BrainInstance("mcp", "b1/src/0", DateTimeOffset.UnixEpoch, null),
            new BrainInstance("mcp", "b1/src/1", DateTimeOffset.UnixEpoch, null),
            new BrainInstance("mcp", "b1/src/2", DateTimeOffset.UnixEpoch, null),
            new BrainInstance("mcp", "b1/src/3", DateTimeOffset.UnixEpoch, null),
        };

        var delaysMs = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["src/0"] = 120,
            ["src/1"] = 10,
            ["src/2"] = 80,
            ["src/3"] = 5,
        };

        var observer = new FakeBrainObserver(types, (_, _) => Task.FromResult(instances));
        var source = new ToolCapabilitySource(observer, (_, id) => new FakeToolSource(async token =>
        {
            var delay = delaysMs.GetValueOrDefault(id.Key, 0);
            if (delay > 0)
            {
                await Task.Delay(delay, token);
            }

            return new ToolSet(
                id.Key,
                [new ToolDescriptor($"op_{id.Key}", id.Key, "desc", "{}", false)]);
        }));

        using var scope = OrleansCallerAmbient.Instance.Enter(new Caller(new Actor.Kernel(), new BrainId("b1")));
        var capabilities = await source.Read("b1", ct);

        Assert.Equal(
            ["b1/src/0", "b1/src/1", "b1/src/2", "b1/src/3"],
            capabilities.Select(static c => c.Key).ToArray());
    }

    [Fact]
    public async Task ReadSkipsFailingSourcesAndReturnsHealthyTools()
    {
        var ct = TestContext.Current.CancellationToken;
        var types = new[]
        {
            new BrainType(typeof(IMcpToolConnection).FullName!, "mcp", TypeKind.Neuron, "test", "MCP", [], []),
        };

        var instances = new[]
        {
            new BrainInstance("mcp", "b1/src/ok1", DateTimeOffset.UnixEpoch, null),
            new BrainInstance("mcp", "b1/src/fail", DateTimeOffset.UnixEpoch, null),
            new BrainInstance("mcp", "b1/src/ok2", DateTimeOffset.UnixEpoch, null),
        };

        var observer = new FakeBrainObserver(types, (_, _) => Task.FromResult(instances));
        var source = new ToolCapabilitySource(observer, (_, id) => new FakeToolSource(_ =>
        {
            if (id.Key.Contains("fail", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Simulated source outage.");
            }

            return Task.FromResult(new ToolSet(
                id.Key,
                [new ToolDescriptor($"op_{id.Key}", id.Key, "desc", "{}", false)]));
        }));

        using var scope = OrleansCallerAmbient.Instance.Enter(new Caller(new Actor.Kernel(), new BrainId("b1")));
        var capabilities = await source.Read("b1", ct);

        Assert.Equal(["b1/src/ok1", "b1/src/ok2"], capabilities.Select(static c => c.Key).ToArray());
    }

    [Fact]
    public async Task ReadPropagatesOperationCanceledExceptionWhenCancelled()
    {
        using var cts = new CancellationTokenSource();
        var types = new[]
        {
            new BrainType(typeof(IMcpToolConnection).FullName!, "mcp", TypeKind.Neuron, "test", "MCP", [], []),
        };
        var instances = new[]
        {
            new BrainInstance("mcp", "b1/src/slow", DateTimeOffset.UnixEpoch, null),
        };

        var observer = new FakeBrainObserver(types, (_, _) => Task.FromResult(instances));
        var source = new ToolCapabilitySource(observer, (_, _) => new FakeToolSource(async token =>
        {
            await cts.CancelAsync();
            token.ThrowIfCancellationRequested();
            return new ToolSet("slow", []);
        }));

        using var scope = OrleansCallerAmbient.Instance.Enter(new Caller(new Actor.Kernel(), new BrainId("b1")));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.Read("b1", cts.Token));
    }

    [Fact]
    public async Task ReadRejectsCrossBrainBeforeDispatchingAnyRpcs()
    {
        var ct = TestContext.Current.CancellationToken;
        var typesCalled = 0;
        var instancesCalled = 0;
        var toolsCalled = 0;

        var observer = new FakeBrainObserver(
            [],
            (_, _) =>
            {
                Interlocked.Increment(ref instancesCalled);
                return Task.FromResult(Array.Empty<BrainInstance>());
            },
            onTypes: () => Interlocked.Increment(ref typesCalled));

        var source = new ToolCapabilitySource(observer, (_, _) => new FakeToolSource(_ =>
        {
            Interlocked.Increment(ref toolsCalled);
            return Task.FromResult(new ToolSet("nope", []));
        }));

        using var scope = OrleansCallerAmbient.Instance.Enter(new Caller(new Actor.Kernel(), new BrainId("brain-a")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => source.Read("brain-b", ct));

        Assert.Equal(0, typesCalled);
        Assert.Equal(0, instancesCalled);
        Assert.Equal(0, toolsCalled);
    }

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

    private sealed class FakeToolSource(Func<CancellationToken, Task<ToolSet>> readTools) : IToolSource
    {
        public Task<ToolSet> Tools(CancellationToken ct = default) => readTools(ct);

        public Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default)
            => Task.FromResult(new ToolResult(true, "{}", []));
    }

    private sealed class FakeBrainObserver(
        BrainType[] types,
        Func<string, CancellationToken, Task<BrainInstance[]>> listInstances,
        Action? onTypes = null) : IBrainObserver
    {
        public async IAsyncEnumerable<BrainInstance> Instances<T>([EnumeratorCancellation] CancellationToken cancellationToken) where T : class
        {
            await Task.CompletedTask;
            yield break;
        }

        public async IAsyncEnumerable<BrainInstance> Instances(string? type, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var items = await listInstances(type ?? string.Empty, cancellationToken);
            foreach (var item in items)
            {
                yield return item;
            }
        }

        public Task<BrainType[]> Types(CancellationToken cancellationToken = default)
        {
            onTypes?.Invoke();
            return Task.FromResult(types);
        }

        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult(Array.Empty<string>());
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult(Array.Empty<ObservedWire>());

        public async IAsyncEnumerable<SignalDelivery> Deliveries([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task<JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => Task.FromResult<JsonElement?>(null);
    }
}
