using IntoChat.OS.Modules.Apps.Flows;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.OS.Modules.Devices.Link;

namespace IntoChat.OS.Modules.Devices.Tests.Unit.Link;

// The worker half of the cloud tunnel in memory: queues RemoteSynapseCalls for /tunnel/next and records what the PC answers
// on /tunnel/{callId}/result and /tunnel/{callId}/stream. Each queued call uses the payload's job id as its call id.
internal sealed class FakeTunnelRelay
{
    private const string TunnelPrefix = CircleRoutes.Prefix + "/tunnel/";

    private readonly ConcurrentQueue<RemoteSynapseCall> _calls = new();
    private readonly ConcurrentDictionary<string, RemoteSynapseResult> _results = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, List<RemoteSynapseChunk>> _streams = new(StringComparer.Ordinal);
    private int _polls;

    public int Polls => Volatile.Read(ref _polls);

    // Replaces the queue for /tunnel/next; null answers 204.
    public Func<CancellationToken, Task<RemoteSynapseCall?>>? PollOverride { get; set; }

    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? StreamOverride { get; set; }

    public void Enqueue(RemoteSynapseCall call) => _calls.Enqueue(call);

    public void EnqueueChat(DeviceChatJob job, bool streaming = true)
        => Enqueue(Call(job.JobId, RemoteSynapseCapabilities.Chat, job, DeviceWireJson.Default.DeviceChatJob, streaming));

    public void EnqueueSandbox(ConnectedSandboxRequest job, bool streaming = false)
        => Enqueue(Call(job.JobId, RemoteSynapseCapabilities.Sandbox, job, DeviceWireJson.Default.ConnectedSandboxRequest, streaming));

    public void EnqueueResource(PcResourceRequest job, bool streaming = false)
        => Enqueue(Call(job.JobId, RemoteSynapseCapabilities.PcResource, job, DeviceWireJson.Default.PcResourceRequest, streaming));

    public void EnqueueEngineering(ConnectedEngineeringRequest job, bool streaming = true)
        => Enqueue(Call(job.JobId, RemoteSynapseCapabilities.Engineering, job, EngineeringWireJson.Default.ConnectedEngineeringRequest, streaming));

    public static RemoteSynapseCall Call<T>(string callId, string capability, T payload, JsonTypeInfo<T> typeInfo, bool streaming)
        => new(callId, capability, JsonSerializer.Serialize(payload, typeInfo), streaming, TargetMachineId: null);

    // The relay's unary answer to a dispatched call: the PC's payload wrapped in a RemoteSynapseResult.
    public static HttpResponseMessage Answer<T>(RemoteSynapseCall call, T payload, JsonTypeInfo<T> typeInfo)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(
                    new RemoteSynapseResult(call.CallId, Ok: true, JsonSerializer.Serialize(payload, typeInfo), Error: null),
                    DeviceWireJson.Default.RemoteSynapseResult),
                Encoding.UTF8,
                new MediaTypeHeaderValue("application/json")),
        };

    public RemoteSynapseResult? Result(string callId) => _results.TryGetValue(callId, out var result) ? result : null;

    public IReadOnlyList<RemoteSynapseChunk> Chunks(string callId) => _streams.TryGetValue(callId, out var chunks) ? chunks : [];

    public T? ResultPayload<T>(string callId, JsonTypeInfo<T> typeInfo)
        where T : class
        => Result(callId) is { PayloadJson: { } payload } ? JsonSerializer.Deserialize(payload, typeInfo) : null;

    public IReadOnlyList<T> ChunkPayloads<T>(string callId, JsonTypeInfo<T> typeInfo)
        => [.. Chunks(callId).Where(static c => c.PayloadJson is not null).Select(c => JsonSerializer.Deserialize(c.PayloadJson!, typeInfo)!)];

    // Answers a tunnel route, or null when the request is not one.
    public async Task<HttpResponseMessage?> TryHandle(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path == DeviceRoutes.TunnelNext && request.Method == HttpMethod.Get)
        {
            Interlocked.Increment(ref _polls);
            var call = PollOverride is not null
                ? await PollOverride(ct)
                : (_calls.TryDequeue(out var queued) ? queued : null);
            return call is null
                ? new HttpResponseMessage(HttpStatusCode.NoContent)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(call, DeviceWireJson.Default.RemoteSynapseCall),
                        Encoding.UTF8,
                        new MediaTypeHeaderValue("application/json")),
                };
        }

        if (!path.StartsWith(TunnelPrefix, StringComparison.Ordinal) || request.Method != HttpMethod.Post)
        {
            return null;
        }

        if (path.EndsWith("/result", StringComparison.Ordinal))
        {
            var callId = Uri.UnescapeDataString(path[TunnelPrefix.Length..^"/result".Length]);
            var body = await request.Content!.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize(body, DeviceWireJson.Default.RemoteSynapseResult)!;
            Assert.Equal(callId, result.CallId);
            _results[callId] = result;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (path.EndsWith("/stream", StringComparison.Ordinal))
        {
            if (StreamOverride is not null)
            {
                return await StreamOverride(request, ct);
            }

            var callId = Uri.UnescapeDataString(path[TunnelPrefix.Length..^"/stream".Length]);
            Assert.Equal("application/x-ndjson", request.Content!.Headers.ContentType?.MediaType);
            var ndjson = await request.Content.ReadAsStringAsync(ct);
            var chunks = ndjson
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(static line => JsonSerializer.Deserialize(line, DeviceWireJson.Default.RemoteSynapseChunk)!)
                .ToList();
            Assert.All(chunks, chunk => Assert.Equal(callId, chunk.CallId));
            _streams[callId] = chunks;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        return null;
    }
}
