using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices.Link;

namespace IntoChat.OS.Modules.Devices.Link.Tests.Unit;

public sealed class CircleWireFacts
{
    private static readonly DateTimeOffset At = new(2026, 10, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CircleRoutesTunnelEnvelopesEnrollWireAndDeviceChunksMatchFrozenContracts()
    {
        Assert.Equal(("/circle/v1/enroll", "/circle/v1/refresh", "/circle/v1/leave", "/circle/v1/status", "X-Machine-Proof"),
            (CircleRoutes.Enroll, CircleRoutes.Refresh, CircleRoutes.Leave, CircleRoutes.Status, CircleRoutes.MachineProofHeader));
        Assert.Equal(("/circle/v1/compute/nodes", 25), (DeviceRoutes.ComputeNodes, DeviceRoutes.WaitSeconds));
        Assert.Equal(("/circle/v1/tunnel/next", "/circle/v1/tunnel/dispatch", "/circle/v1/tunnel/c%201/result", "/circle/v1/tunnel/c%2F1/stream"),
            (DeviceRoutes.TunnelNext, DeviceRoutes.TunnelDispatch, DeviceRoutes.TunnelResultFor("c 1"), DeviceRoutes.TunnelStreamFor("c/1")));
        Assert.Equal(["chat", "sandbox", "engineering", "pc-resource"],
            [RemoteSynapseCapabilities.Chat, RemoteSynapseCapabilities.Sandbox, RemoteSynapseCapabilities.Engineering, RemoteSynapseCapabilities.PcResource]);
        Assert.Equal("/circle/v1/files/b1/docs/a%20b.txt", CircleRoutes.FilesFor("b1", "/docs//a b.txt"));

        const string call = """{"callId":"c1","capability":"sandbox","payloadJson":"{}","streaming":true,"targetMachineId":"m1"}""";
        const string result = """{"callId":"c1","ok":true,"payloadJson":"{}","error":null}""";
        const string chunk = """{"callId":"c1","seq":3,"payloadJson":"{}","done":false,"error":null}""";
        Assert.Equal(call, JsonSerializer.Serialize(new RemoteSynapseCall("c1", "sandbox", "{}", true, "m1"), DeviceWireJson.Default.RemoteSynapseCall));
        Assert.Equal(result, JsonSerializer.Serialize(new RemoteSynapseResult("c1", true, "{}", null), DeviceWireJson.Default.RemoteSynapseResult));
        Assert.Equal(chunk, JsonSerializer.Serialize(new RemoteSynapseChunk("c1", 3, "{}", false, null), DeviceWireJson.Default.RemoteSynapseChunk));

        var pcJob = new PcResourceRequest("res-1", "owner", ClientComputeConsentPolicy.ConsoleCapability, "run", "{\"command\":\"dir\"}", "proof", 30);
        var payload = JsonSerializer.Serialize(pcJob, DeviceWireJson.Default.PcResourceRequest);
        var envBack = JsonSerializer.Deserialize(JsonSerializer.Serialize(new RemoteSynapseCall("res-1", RemoteSynapseCapabilities.PcResource, payload, false), DeviceWireJson.Default.RemoteSynapseCall), DeviceWireJson.Default.RemoteSynapseCall)!;
        Assert.Equal(pcJob, JsonSerializer.Deserialize(envBack.PayloadJson, DeviceWireJson.Default.PcResourceRequest));

        var enrollResp = new EnrollResponse("m1", "at", At, "rt", At.AddDays(30), new CircleInfo("c1", "Friends", "member"), true, new CircleEndpoints("j", "s", "f"));
        Assert.Equal(enrollResp, JsonSerializer.Deserialize(JsonSerializer.Serialize(enrollResp, DeviceWireJson.Default.EnrollResponse), DeviceWireJson.Default.EnrollResponse));

        foreach (var (kind, wire) in new[] { (EnrollErrorKind.Rejected, "rejected"), (EnrollErrorKind.Expired, "expired"), (EnrollErrorKind.RateLimited, "rate_limited") })
        {
            var errJson = JsonSerializer.Serialize(new EnrollError(kind), DeviceWireJson.Default.EnrollError);
            Assert.Equal($$"""{"kind":"{{wire}}"}""", errJson);
            Assert.Equal(kind, JsonSerializer.Deserialize(errJson, DeviceWireJson.Default.EnrollError)!.Kind);
        }

        var enrollReq = new EnrollRequest("CODE-1", "spki", "machine", "Desk", "Windows 11");
        Assert.Equal(enrollReq, JsonSerializer.Deserialize(JsonSerializer.Serialize(enrollReq, DeviceWireJson.Default.EnrollRequest), DeviceWireJson.Default.EnrollRequest));

        var chatJob = new DeviceChatJob("job-1", "qwen2.5-coder:14b", [new DeviceMessage("user", "Say hi.")], 0.2f, 256, "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01");
        Assert.Equal(chatJob.Messages, JsonSerializer.Deserialize(JsonSerializer.Serialize(chatJob, DeviceWireJson.Default.DeviceChatJob), DeviceWireJson.Default.DeviceChatJob)!.Messages);

        foreach (var dc in new DeviceChunk[] { new("hello\nworld\r\nline 2"), new(null, Done: true, InputTokens: 12, OutputTokens: 34), new(null, Done: true, Error: "not-ready") })
        {
            var json = JsonSerializer.Serialize(dc, DeviceWireJson.Default.DeviceChunk);
            Assert.DoesNotContain('\n', json);
            Assert.Equal(dc, JsonSerializer.Deserialize(json, DeviceWireJson.Default.DeviceChunk));
        }
    }
}
