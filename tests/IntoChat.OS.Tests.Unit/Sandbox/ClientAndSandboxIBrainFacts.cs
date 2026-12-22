using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Engine;
using IntoChat.OS.Invocation;
using IntoChat.OS.Kernel.Sandbox;
using IntoChat.OS.Sandbox;
using IntoChat.OS.Sandbox.Wire;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Sandbox;

public sealed class ClientAndSandboxIBrainFacts
{
    [Signal("test.brain-edge.ping")]
    public sealed record PingSignal(string Message) : Signal;

    [Signal("test.brain-edge.pong")]
    public sealed record PongSignal(string Reply) : Signal;

    private sealed class EchoNeuron(NeuronId id) : INeuron
    {
        public NeuronId Id { get; } = id;

        public async IAsyncEnumerable<Signal> ProcessAsync(
            ReadOnlyMemory<Signal> signals,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Yield();
            for (var i = 0; i < signals.Length; i++)
            {
                if (signals.Span[i] is PingSignal ping)
                {
                    yield return new PongSignal($"echo:{ping.Message}");
                }
            }
        }
    }

    [Fact]
    public async Task IntoChatClient_IBrain_roundtrips_synapses_send_ask_propagate_learn_and_disconnect()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId("test-brain");
        await using var engineBrain = new DigitalBrain.Engine.Brain(brainId);
        var echoId = new NeuronId(brainId, "echo", "one");
        await engineBrain.MountAsync(new EchoNeuron(echoId), ct);

        using var http = new HttpClient(new InMemoryBrainEdgeHandler(engineBrain));
        var client = new IntoChatClient(brainId.Value, "brainstorming", new Uri("http://kernel.local"), "tok", http);
        IBrain brain = client;

        var synapse = WeightedSynapse.Plastic<PingSignal>(new SynapseId("syn.ping"), NeuronTarget.All, echoId, 0.8f, knowledge: new KnowledgeId("skill/brainstorming"));
        await brain.ConnectAsync(synapse, ct);
        var listed = await brain.GetSynapsesAsync(ct);
        Assert.Contains(listed.OfType<WeightedSynapse>(), s => s.Id == new SynapseId("syn.ping"));

        var cause = await brain.SendAsync(new PingSignal("hello"), ct);
        Assert.NotEqual(default, cause);

        var reply = await brain.AskAsync<PongSignal>(new PingSignal("ask"), ct);
        Assert.Equal("echo:ask", reply.Signal.Reply);

        var propagated = new List<Impulse<Signal>>();
        await foreach (var imp in brain.PropagateAsync(new PingSignal("prop"), ct))
        {
            propagated.Add(imp);
        }

        Assert.Contains(propagated, i => i.Signal is PongSignal { Reply: "echo:prop" });
        await brain.LearnAsync(reply.Cause, new Outcome(1f), ct);
        await brain.DisconnectAsync(new SynapseId("syn.ping"), ct);
        Assert.DoesNotContain((await brain.GetSynapsesAsync(ct)).OfType<WeightedSynapse>(), s => s.Id == new SynapseId("syn.ping"));
    }

    [Fact]
    public async Task IntoChatClient_IBrain_still_rejects_MountAsync_and_UnmountAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId("test-brain");
        await using var engineBrain = new DigitalBrain.Engine.Brain(brainId);
        using var http = new HttpClient(new InMemoryBrainEdgeHandler(engineBrain));
        IBrain brain = new IntoChatClient(brainId.Value, "brainstorming", new Uri("http://kernel.local"), "tok", http);
        var echo = new EchoNeuron(new NeuronId(brainId, "echo", "one"));

        await Assert.ThrowsAsync<NotSupportedException>(() => brain.MountAsync(echo, ct).AsTask());
        await Assert.ThrowsAsync<NotSupportedException>(() => brain.UnmountAsync(echo.Id, ct).AsTask());
    }

    private sealed class InMemoryBrainEdgeHandler(IBrain brain) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(ct);

            if (request.Method == HttpMethod.Get && path == "/edge/sandbox/brain/synapses")
            {
                var wires = (await brain.GetSynapsesAsync(ct)).Select(SandboxEdgeEndpoints.ToSynapseWire).ToArray();
                return JsonResponse(JsonSerializer.Serialize(wires, SandboxWireJsonContext.Default.SandboxSynapseWireArray));
            }

            if (request.Method == HttpMethod.Post && path == "/edge/sandbox/brain/synapses")
            {
                var wire = JsonSerializer.Deserialize(body, SandboxWireJsonContext.Default.SandboxSynapseWire)!;
                var synapse = SandboxEdgeEndpoints.FromSynapseWire(brain.Id, wire);
                await brain.ConnectAsync(synapse, ct);
                return JsonResponse(JsonSerializer.Serialize(SandboxEdgeEndpoints.ToSynapseWire(synapse), SandboxWireJsonContext.Default.SandboxSynapseWire));
            }

            if (request.Method == HttpMethod.Delete && path.StartsWith("/edge/sandbox/brain/synapses/", StringComparison.Ordinal))
            {
                var id = Uri.UnescapeDataString(path["/edge/sandbox/brain/synapses/".Length..]);
                await brain.DisconnectAsync(new SynapseId(id), ct);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return await HandleSignalRoutesAsync(path, body, ct);
        }

        private async Task<HttpResponseMessage> HandleSignalRoutesAsync(string path, string body, CancellationToken ct)
        {
            if (path == "/edge/sandbox/brain/send")
            {
                var req = JsonSerializer.Deserialize(body, SandboxWireJsonContext.Default.SandboxSignalRequest)!;
                var signal = DecodeTestSignal(req.SignalName, req.PayloadJson);
                var cause = await brain.SendAsync(signal, ct);
                var ack = new SandboxSignalAckWire(true, req.SignalName, cause.ToString());
                return JsonResponse(JsonSerializer.Serialize(ack, SandboxWireJsonContext.Default.SandboxSignalAckWire));
            }

            if (path == "/edge/sandbox/brain/ask")
            {
                var req = JsonSerializer.Deserialize(body, SandboxWireJsonContext.Default.SandboxAskWireRequest)!;
                var signal = DecodeTestSignal(req.RequestSignalName, req.RequestPayloadJson);
                await foreach (var imp in brain.PropagateAsync(signal, ct))
                {
                    if (imp.Signal is PongSignal)
                    {
                        return JsonResponse(JsonSerializer.Serialize(SandboxEdgeEndpoints.ToImpulseWire(imp), SandboxWireJsonContext.Default.SandboxImpulseWire));
                    }
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            if (path == "/edge/sandbox/brain/propagate")
            {
                var req = JsonSerializer.Deserialize(body, SandboxWireJsonContext.Default.SandboxSignalRequest)!;
                var signal = DecodeTestSignal(req.SignalName, req.PayloadJson);
                var list = new List<SandboxImpulseWire>();
                await foreach (var imp in brain.PropagateAsync(signal, ct)) { list.Add(SandboxEdgeEndpoints.ToImpulseWire(imp)); }
                return JsonResponse(JsonSerializer.Serialize(list.ToArray(), SandboxWireJsonContext.Default.SandboxImpulseWireArray));
            }

            if (path == "/edge/sandbox/brain/learn")
            {
                var req = JsonSerializer.Deserialize(body, SandboxWireJsonContext.Default.SandboxLearnWireRequest)!;
                await brain.LearnAsync(CauseId.Parse(req.CauseId, CultureInfo.InvariantCulture), new Outcome(req.Valence), ct);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static Signal DecodeTestSignal(string signalName, string payloadJson)
            => signalName.Contains("Ping", StringComparison.OrdinalIgnoreCase)
                ? JsonSerializer.Deserialize<PingSignal>(payloadJson, RuntimeProtocol.OptionsFor(typeof(PingSignal)))!
                : JsonSerializer.Deserialize<PongSignal>(payloadJson, RuntimeProtocol.OptionsFor(typeof(PongSignal)))!;

        private static HttpResponseMessage JsonResponse(string json)
            => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
