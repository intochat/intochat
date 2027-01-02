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
    private const string TypeArgument = "type argument";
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
        Assert.Equal(new SparkNodeMemoryWire(120, 40, 80, 0.25, AgeSec: 0), health.Pgx2);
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
        Assert.Null(health.Engine);
    }

    [Fact]
    public async Task ClusterHealthCarriesTheEngineBlockImageDigestsSwapRatesAndPressure()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.Engines.MetricsPage = NvidiaSparkBenchFacts.Recorded("vllm-metrics.txt");
        host.Engines.VersionReply = """{"version":"0.20.1"}""";
        var (head, worker) = ($"sha256:{new string('a', 64)}", $"sha256:{new string('b', 64)}");
        host.Machine.OnRun = (file, _) => new SparkProcessResult(0, $"example/engine@{(file == "ssh" ? worker : head)} example/other@{head}\n", string.Empty);
        host.Machine.Local = new SparkNodeMemoryWire(128, 100, 28, 1.5, SwappedInMib: 10, SwappedOutMib: 40, PressureSomeAvg10: 1.25, PressureFullAvg10: 0.5);

        var first = await GetHealthAsync(host);
        Assert.Equal(new SparkEngineWire(12_040, 24_080, 15_010, 21_340, 2, 1, 0.0817, "0.20.1", head, worker), first.Engine);
        Assert.Equal((1.25, 0.5), (first.Pgx1.PressureSomeAvg10, first.Pgx1.PressureFullAvg10));
        Assert.Null(first.Pgx1.SwapInMibPerSec);

        host.Clock.Advance(TimeSpan.FromSeconds(10));
        host.Machine.Local = host.Machine.Local with { SwappedInMib = 30, SwappedOutMib = 40 };
        var second = await GetHealthAsync(host);
        Assert.Equal((2.0, 0.0), (second.Pgx1.SwapInMibPerSec, second.Pgx1.SwapOutMibPerSec));

        // The node has booted again and counts from zero.
        host.Clock.Advance(TimeSpan.FromSeconds(10));
        host.Machine.Local = host.Machine.Local with { SwappedInMib = 1 };
        Assert.Null((await GetHealthAsync(host)).Pgx1.SwapInMibPerSec);
    }

    [Fact]
    public async Task ImageDigestsAreAskedForOnceAMinuteAndAFailedReadLeavesThemOut()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.Machine.OnRun = static (_, _) => throw new InvalidOperationException("docker is not there");

        var engine = (await GetHealthAsync(host)).Engine;
        Assert.Equal(new SparkEngineWire(Version: "0.0.0"), engine);
        Assert.Equal(2, host.Machine.Runs.Count);

        await GetHealthAsync(host);
        Assert.Equal(2, host.Machine.Runs.Count);

        host.Clock.Advance(TimeSpan.FromMinutes(1));
        await GetHealthAsync(host);
        Assert.Equal(4, host.Machine.Runs.Count);
    }

    [Fact]
    public async Task AWorkerThatAnswersTooLateKeepsTheLastMemoryAndTheHealthAnswer()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        await GetHealthAsync(host);

        host.Machine.WorkerError = new OperationCanceledException("ssh took longer than its limit");
        host.Clock.Advance(TimeSpan.FromSeconds(15));

        var late = (await GetHealthAsync(host)).Pgx2;
        Assert.Equal((40, 15), (late?.UsedGib, late?.AgeSec));
        Assert.Equal(2, host.Machine.WorkerReads);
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

        // However long the worker stays silent, its figures stay. Their age tells.
        host.Machine.Worker = null;
        host.Clock.Advance(TimeSpan.FromHours(1));
        var old = (await GetHealthAsync(host)).Pgx2;
        Assert.Equal((90, 3600), (old?.UsedGib, old?.AgeSec));
        Assert.Equal(3, host.Machine.WorkerReads);
    }

    [Theory]
    [InlineData("/v1/chat/completions", """{"model":"deepseek-v4-flash","stream":true,"messages":[]}""", "deepseek-v4-flash")]
    [InlineData("/v1/chat/completions", """{"model":"deepseek-v4-flash","messages":[]}""", "deepseek-v4-flash")]
    [InlineData("/v1/images/generations", """{"prompt":"a cat"}""", "flux-schnell")]
    public async Task ARequestThatItsCallerStopsLeavesAMetricsRow(string path, string body, string model)
    {
        using var limit = VoiceLimit();
        await using var host = await NvidiaSparkTestHost.StartAsync(limit.Token);
        var streamed = body.Contains("stream", StringComparison.Ordinal);
        if (streamed) { host.Engines.OnStream = static _ => "data: {\"choices\":[{\"delta\":{\"content\":\"hi\"}}]}\n\n"; }
        host.Engines.Stuck = host.Machine.Stuck = true;

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        var sending = host.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token);
        if (streamed)
        {
            using var response = await sending;
            await using var answer = await response.Content.ReadAsStreamAsync(limit.Token);
            Assert.True(await answer.ReadAsync(new byte[16], limit.Token) > 0);
        }
        else
        {
            while (host.Engines.Requests.IsEmpty && host.Machine.Runs.IsEmpty) { await Task.Delay(10, limit.Token); }
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
        }

        var metrics = host.Services.GetRequiredService<NvidiaSparkMetrics>();
        while (metrics.Snapshot().Count == 0) { await Task.Delay(10, limit.Token); }
        var row = Assert.Single(metrics.Snapshot().Entries);
        Assert.Equal((path, model, streamed, 499), (row.Endpoint, row.RequestedModel, row.Stream, row.Status));
        Assert.True(row.WallMs > 0);
    }

    [Theory]
    [InlineData("/v1/chat/completions", """{"model":"intochat/auto","messages":[]}""")]
    [InlineData("/v1/images/generations", """{"prompt":"a cat"}""")]
    public async Task AnEngineThatRefusesOrAnImageThatTakesTooLongLeavesAMetricsRow(string path, string body)
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.Engines.Up.Clear();
        host.Machine.OnRun = static (_, _) => throw new OperationCanceledException("the image took longer than its limit");

        Assert.Equal(HttpStatusCode.InternalServerError, await StatusAsync(PostAsync(host, path, body)));

        var row = Assert.Single(host.Services.GetRequiredService<NvidiaSparkMetrics>().Snapshot().Entries);
        Assert.Equal((path, 500), (row.Endpoint, row.Status));
    }

    [Fact]
    public async Task EveryRouteRunsOnTheFakesAlone()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        Assert.Equal(
            [nameof(SparkProcessRunner), nameof(SparkNodeMemoryReader), nameof(SparkFileProbe)],
            host.PackageSeams.Select(static seam => seam?.Name));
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
        var composeFile = Path.Combine("/fake/compose", "docker-compose.yml");
        host.Machine.Files[composeFile] = true;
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

        static string DigestCommand(string container)
            => $"docker image inspect --format '{{{{join .RepoDigests \" \"}}}}' \"$(docker inspect --format '{{{{.Image}}}}' {container})\"";
        Assert.Collection(
            host.Machine.Runs,
            static head => Assert.Equal($"/bin/sh -c {DigestCommand("pgx-vllm-head")}", $"{head.FileName} {string.Join(' ', head.Args)}"),
            static worker => Assert.Equal(
                $"ssh -o BatchMode=yes -o ConnectTimeout=5 tester@{NvidiaSparkTestHost.WorkerHost} {DigestCommand("pgx-vllm-worker")}",
                $"{worker.FileName} {string.Join(' ', worker.Args)}"),
            start => Assert.Equal(
                $"docker compose -f {composeFile} --profile on-demand up -d llamacpp-muse",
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

        // System.IO, apart from joining paths and bytes in memory. The endpoints read an engine's reply.
        var fileCalls = calls
            .Where(static call => call.Type.StartsWith("System.IO.", StringComparison.Ordinal)
                && call.Type is not ("System.IO.Path" or "System.IO.Stream" or "System.IO.MemoryStream" or "System.IO.TextReader"))
            .ToLookup(static call => call.InSpecs);
        Assert.Equal(
            ["NvidiaSparkEndpoints System.IO.StreamReader", "SparkFileProbe System.IO.File", "SparkNodeMemoryReader System.IO.File"],
            fileCalls[false].Select(static call => $"{call.Caller} {call.Type}").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.Equal([new Call(nameof(NvidiaSparkTestHostFacts), true, "System.IO.File", nameof(File.OpenRead))], fileCalls[true]);

        // The package's registration is the only code that names the real seams, next to the generated list of all its
        // types. In a spec only the test host runs that registration, and it puts fakes in their place.
        Assert.Equal(
            ["AssemblyTypeRegistry_Nvidia_Software_Spark", nameof(NvidiaSparkSoftware)],
            CallersOf(calls, nameof(SparkProcessRunner), nameof(SparkNodeMemoryReader), nameof(SparkFileProbe)));
        Assert.Empty(calls
            .Where(static call => call.Member == ".ctor")
            .Where(static call => call.Type is nameof(NvidiaSparkClusterService) or nameof(NvidiaSparkPersonaPlexBridge)
                or nameof(NvidiaSparkAccelerator) or nameof(NvidiaSparkDiscoveryResponder))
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
    /// Every method this assembly names in a call, newobj or ldftn, and every type it names as a type argument of one
    /// or in a typeof. The bytes are not decoded as instructions, so an operand can look like a call by chance; that can
    /// add a caller, never hide one. Not seen: reflection by name, and what code in another assembly does when called.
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
                if (il[i] is not (0x28 or 0x6F or 0x73 or 0x06 or 0x07 or 0xD0)) { continue; } // call, callvirt, newobj, ldftn, ldvirtftn, ldtoken
                var token = il[i + 1] | (il[i + 2] << 8) | (il[i + 3] << 16) | (il[i + 4] << 24);
                calls.AddRange(Targets(metadata, token).Select(target => new Call(caller, inSpecs, target.Type, target.Member)));
            }
        }

        return calls;
    }

    private static IEnumerable<(string Type, string Member)> Targets(MetadataReader metadata, int token)
    {
        var row = token & 0xFFFFFF;
        if (row == 0
            || !MetadataTokens.TryGetTableIndex((HandleKind)(token >>> 24), out var table)
            || row > metadata.GetTableRowCount(table))
        {
            return [];
        }

        var handle = MetadataTokens.EntityHandle(token);
        switch (handle.Kind)
        {
            case HandleKind.MethodDefinition:
                var defined = metadata.GetMethodDefinition((MethodDefinitionHandle)handle);
                return MemberOf(metadata, defined.GetDeclaringType(), defined.Name);
            case HandleKind.MemberReference:
                var referenced = metadata.GetMemberReference((MemberReferenceHandle)handle);
                return MemberOf(metadata, referenced.Parent, referenced.Name);
            case HandleKind.MethodSpecification:
                var generic = metadata.GetMethodSpecification((MethodSpecificationHandle)handle);
                return Targets(metadata, MetadataTokens.GetToken(generic.Method))
                    .Concat(TypesIn(metadata, generic.Signature).Select(static type => (type, TypeArgument)));
            default:
                return TypesIn(metadata, handle).Select(static type => (type, "typeof"));
        }
    }

    /// <summary>A generic type is named first in its signature, then its type arguments.</summary>
    private static IEnumerable<(string Type, string Member)> MemberOf(MetadataReader metadata, EntityHandle type, StringHandle member)
        => TypesIn(metadata, type).Select((name, index) => (name, index == 0 ? metadata.GetString(member) : TypeArgument));

    private static IEnumerable<string> TypesIn(MetadataReader metadata, EntityHandle handle)
    {
        switch (handle.Kind)
        {
            case HandleKind.TypeDefinition:
                return [metadata.GetString(metadata.GetTypeDefinition((TypeDefinitionHandle)handle).Name)];
            case HandleKind.TypeReference:
                var type = metadata.GetTypeReference((TypeReferenceHandle)handle);
                return [$"{metadata.GetString(type.Namespace)}.{metadata.GetString(type.Name)}"];
            case HandleKind.TypeSpecification:
                return TypesIn(metadata, metadata.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
            default:
                return [];
        }
    }

    /// <summary>Every type a signature names, however deep inside other generics. Tried at each byte, like the calls.</summary>
    private static List<string> TypesIn(MetadataReader metadata, BlobHandle signature)
    {
        var types = new List<string>();
        var blob = metadata.GetBlobReader(signature);
        for (var i = 0; i + 1 < blob.Length; i++)
        {
            blob.Offset = i;
            if (blob.ReadByte() is not ((byte)SignatureTypeKind.Class or (byte)SignatureTypeKind.ValueType)) { continue; }
            var type = blob.ReadTypeHandle();
            if (type.Kind is not (HandleKind.TypeDefinition or HandleKind.TypeReference)) { continue; }
            types.AddRange(Targets(metadata, MetadataTokens.GetToken(type)).Select(static target => target.Type));
        }

        return types;
    }

    private static (string Name, bool InSpecs) OutermostType(MetadataReader metadata, TypeDefinitionHandle handle)
    {
        var type = metadata.GetTypeDefinition(handle);
        while (!type.GetDeclaringType().IsNil) { type = metadata.GetTypeDefinition(type.GetDeclaringType()); }
        return (metadata.GetString(type.Name), metadata.GetString(type.Namespace).EndsWith(".Specs", StringComparison.Ordinal));
    }

    private sealed record Call(string Caller, bool InSpecs, string Type, string Member);
}
