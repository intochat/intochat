using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Nvidia.Software.Spark.Internal;
using Xunit;

namespace Nvidia.Software.Spark.Specs;

public sealed class NvidiaSparkTestHostFacts
{
    private static readonly TimeSpan VoiceWait = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ClusterHealthReportsTheNumbersTheFakesGive()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);

        var health = await GetHealthAsync(host);

        Assert.Equal("ok", health.Status);
        Assert.Equal("2x PGX Spark · 140/248 GiB UMA · 4/4 ready", health.Summary);
        Assert.Equal(new SparkNodeMemoryWire(128, 100, 28, 1.5), health.Pgx1);
        Assert.Equal(new SparkNodeMemoryWire(120, 40, 80, 0.25), health.Pgx2);
        Assert.Equal(1.75, health.SwapUsedGib);
        Assert.Equal(new SparkBackendsStatusWire(true, true, true, true), health.Backends);
        Assert.Equal($"ws://{host.Client.BaseAddress!.Authority}/v1/voice/ws", health.VoiceWsUrl);
    }

    [Fact]
    public async Task ClusterHealthIsDegradedWhenEveryEngineAndTheWorkerAreGone()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.Engines.Up.Clear();
        host.Machine.Worker = null;

        var health = await GetHealthAsync(host);

        Assert.Equal("degraded", health.Status);
        Assert.Equal("2x PGX Spark · 100/128 GiB pgx-1 · 0/4 ready", health.Summary);
        Assert.Null(health.Pgx2);
        Assert.Null(health.VoiceWsUrl);
    }

    [Fact]
    public async Task WorkerMemoryIsReadAgainOnlyWhenFifteenSecondsHavePassedAndAFailedReadKeepsTheLastOne()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        await GetHealthAsync(host);

        host.Machine.Worker = new SparkNodeMemoryWire(120, 90, 30, 0);
        host.Clock.Advance(TimeSpan.FromSeconds(14));
        Assert.Equal(40, (await GetHealthAsync(host)).Pgx2?.UsedGib);
        Assert.Equal(1, host.Machine.WorkerReads);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(90, (await GetHealthAsync(host)).Pgx2?.UsedGib);
        Assert.Equal(2, host.Machine.WorkerReads);

        host.Machine.Worker = null;
        host.Clock.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(90, (await GetHealthAsync(host)).Pgx2?.UsedGib);
        Assert.Equal(3, host.Machine.WorkerReads);
    }

    [Fact]
    public async Task EveryRouteRunsOnTheFakesAlone()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        Assert.Equal([typeof(SparkProcessRunner), typeof(SparkNodeMemoryReader), typeof(SparkFileProbe)], host.PackageSeams);
        Assert.Same(host.Machine, Assert.Single(host.Services.GetServices<ISparkProcessRunner>()));
        Assert.Same(host.Machine, Assert.Single(host.Services.GetServices<ISparkNodeMemoryReader>()));
        Assert.Same(host.Machine, Assert.Single(host.Services.GetServices<ISparkFileProbe>()));

        await GetHealthAsync(host);
        foreach (var path in new[] { "/v1/models", "/cluster/metrics" })
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(host.Client.GetAsync(path, Ct)));
        }

        // Muse is down and its compose file is there, so the chat route starts it.
        host.Engines.Up.TryRemove(NvidiaSparkTestHost.LlamaHost, out _);
        host.Machine.Files["/fake/compose/docker-compose.yml"] = true;
        host.Machine.OnRun = (file, _) =>
        {
            if (file == "docker") { host.Engines.Up[NvidiaSparkTestHost.LlamaHost] = true; }
            return new SparkProcessResult(0, file == "ssh" ? "cGl4ZWxz\n" : string.Empty, string.Empty);
        };
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(PostAsync(host, "/v1/chat/completions", """{"model":"intochat/auto","messages":[]}""")));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(PostAsync(host, "/v1/chat/completions", """{"model":"intochat/uncensored","messages":[]}""")));

        using (var image = await PostAsync(host, "/v1/images/generations", """{"prompt":"a cat"}"""))
        {
            Assert.Contains("\"b64_json\":\"cGl4ZWxz\"", await image.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(PostAsync(host, "/cluster/metrics/reset", "{}")));

        Assert.Collection(
            host.Machine.Runs,
            static start => Assert.Equal(
                "docker compose -f /fake/compose/docker-compose.yml --profile on-demand up -d llamacpp-muse",
                $"{start.FileName} {string.Join(' ', start.Args)}"),
            static draw => Assert.Equal(
                $"ssh -o BatchMode=yes -o ConnectTimeout=5 tester@{NvidiaSparkTestHost.WorkerHost}",
                $"{draw.FileName} {string.Join(' ', draw.Args[..^1])}"));
        Assert.Equal(
            [NvidiaSparkTestHost.LlamaHost, NvidiaSparkTestHost.VllmHost, NvidiaSparkTestHost.VoiceHost],
            host.Engines.Requests.Select(static uri => uri.Host).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void OnlyTheRealSeamsTouchTheMachineAndNoSpecBuildsThem()
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Nvidia.Software.Spark.dll"));
        using var pe = new PEReader(file);
        var calls = ReadCalls(pe);

        Assert.Equal([nameof(SparkProcessRunner)], CallersOf(calls, "System.Diagnostics.Process"));
        Assert.Equal(
            [nameof(NvidiaSparkTestHostFacts), nameof(SparkFileProbe), nameof(SparkNodeMemoryReader)],
            CallersOf(calls, "System.IO.File", "System.IO.FileInfo", "System.IO.FileStream", "System.IO.Directory"));

        // Only the container builds these, and in a spec the container is the test host's, where the seams are fakes.
        Assert.Empty(calls
            .Where(static call => call.Member == ".ctor")
            .Where(static call => call.Type is nameof(SparkProcessRunner) or nameof(SparkNodeMemoryReader) or nameof(SparkFileProbe)
                or nameof(NvidiaSparkClusterService) or nameof(NvidiaSparkPersonaPlexBridge) or nameof(NvidiaSparkAccelerator) or nameof(NvidiaSparkDiscoveryResponder))
            .Select(static call => call.Caller));
        Assert.Equal(
            [nameof(NvidiaSparkTestHost)],
            calls.Where(static call => call is { InSpecs: true, Type: nameof(NvidiaSparkSoftware), Member: nameof(NvidiaSparkSoftware.ConfigureServices) })
                .Select(static call => call.Caller)
                .Distinct(StringComparer.Ordinal));
    }

    [Fact]
    public async Task TwoHostsEachHoldTheirOwnVoiceSession()
    {
        using var limit = VoiceLimit();
        await using var engine = await FakeVoiceEngine.StartAsync(limit.Token);
        await using var first = await NvidiaSparkTestHost.StartAsync(limit.Token, engine.Endpoint);
        await using var second = await NvidiaSparkTestHost.StartAsync(limit.Token, engine.Endpoint);

        using var firstCall = await first.ConnectVoiceAsync(limit.Token);
        Assert.Equal("""{"type":"ready","sample_rate":24000}""", await ReceiveTextAsync(firstCall, limit.Token));
        using var secondCall = await second.ConnectVoiceAsync(limit.Token);
        Assert.Equal("""{"type":"ready","sample_rate":24000}""", await ReceiveTextAsync(secondCall, limit.Token));

        await engine.SayAsync(0, "still here", limit.Token);
        Assert.Equal("""{"type":"text","text":"still here"}""", await ReceiveTextAsync(firstCall, limit.Token));
    }

    [Fact]
    public async Task ASecondVoiceSessionOnOneHostEndsTheFirst()
    {
        using var limit = VoiceLimit();
        await using var engine = await FakeVoiceEngine.StartAsync(limit.Token);
        await using var host = await NvidiaSparkTestHost.StartAsync(limit.Token, engine.Endpoint);

        using var firstCall = await host.ConnectVoiceAsync(limit.Token);
        Assert.Equal("""{"type":"ready","sample_rate":24000}""", await ReceiveTextAsync(firstCall, limit.Token));
        using var secondCall = await host.ConnectVoiceAsync(limit.Token);

        Assert.Null(await ReceiveTextAsync(firstCall, limit.Token));
        Assert.Equal("""{"type":"ready","sample_rate":24000}""", await ReceiveTextAsync(secondCall, limit.Token));
    }

    private static async Task<SparkClusterHealthWire> GetHealthAsync(NvidiaSparkTestHost host)
        => (await host.Client.GetFromJsonAsync("/cluster/health", NvidiaSparkJsonContext.Default.SparkClusterHealthWire, Ct))!;

    private static async Task<HttpResponseMessage> PostAsync(NvidiaSparkTestHost host, string path, string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        return await host.Client.PostAsync(path, content, Ct);
    }

    private static async Task<HttpStatusCode> StatusAsync(Task<HttpResponseMessage> sending)
    {
        using var response = await sending;
        return response.StatusCode;
    }

    private static CancellationTokenSource VoiceLimit()
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(VoiceWait);
        return limit;
    }

    /// <summary>Null when the gateway ended the call, by a close message or by dropping the connection.</summary>
    private static async Task<string?> ReceiveTextAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[4096];
        try
        {
            var received = await socket.ReceiveAsync(buffer, ct);
            return received.MessageType == WebSocketMessageType.Close ? null : Encoding.UTF8.GetString(buffer, 0, received.Count);
        }
        catch (WebSocketException)
        {
            return null;
        }
    }

    private static string[] CallersOf(IEnumerable<Call> calls, params string[] types)
        => [.. calls.Where(call => types.Contains(call.Type, StringComparer.Ordinal)).Select(static call => call.Caller).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Every method this assembly names in a call, newobj or ldftn. The bytes are not decoded as instructions, so an
    /// operand can look like a call by chance; that can only add a caller, never hide one.
    /// </summary>
    private static List<Call> ReadCalls(PEReader pe)
    {
        var metadata = pe.GetMetadataReader();
        var calls = new List<Call>();
        foreach (var handle in metadata.MethodDefinitions)
        {
            var method = metadata.GetMethodDefinition(handle);
            if (method.RelativeVirtualAddress == 0) { continue; }

            var (caller, inSpecs) = OutermostType(metadata, method.GetDeclaringType());
            var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILContent();
            for (var i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] is not (0x28 or 0x6F or 0x73 or 0x06 or 0x07)) { continue; } // call, callvirt, newobj, ldftn, ldvirtftn
                var token = il[i + 1] | (il[i + 2] << 8) | (il[i + 3] << 16) | (il[i + 4] << 24);
                if (Target(metadata, token) is { } target) { calls.Add(new Call(caller, inSpecs, target.Type, target.Member)); }
            }
        }

        return calls;
    }

    private static (string Type, string Member)? Target(MetadataReader metadata, int token)
    {
        var row = token & 0xFFFFFF;
        if (row == 0) { return null; }
        switch (token >>> 24)
        {
            case 0x06 when row <= metadata.GetTableRowCount(TableIndex.MethodDef):
                var defined = metadata.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(row));
                return (metadata.GetString(metadata.GetTypeDefinition(defined.GetDeclaringType()).Name), metadata.GetString(defined.Name));
            case 0x0A when row <= metadata.GetTableRowCount(TableIndex.MemberRef):
                var referenced = metadata.GetMemberReference(MetadataTokens.MemberReferenceHandle(row));
                if (referenced.Parent.Kind != HandleKind.TypeReference) { return null; }
                var type = metadata.GetTypeReference((TypeReferenceHandle)referenced.Parent);
                return ($"{metadata.GetString(type.Namespace)}.{metadata.GetString(type.Name)}", metadata.GetString(referenced.Name));
            default:
                return null;
        }
    }

    private static (string Name, bool InSpecs) OutermostType(MetadataReader metadata, TypeDefinitionHandle handle)
    {
        var type = metadata.GetTypeDefinition(handle);
        while (!type.GetDeclaringType().IsNil) { type = metadata.GetTypeDefinition(type.GetDeclaringType()); }
        return (metadata.GetString(type.Name), metadata.GetString(type.Namespace).EndsWith(".Specs", StringComparison.Ordinal));
    }

    private sealed record Call(string Caller, bool InSpecs, string Type, string Member);
}
