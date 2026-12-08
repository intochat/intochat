using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices.Link;

namespace IntoChat.OS.Modules.Devices.Link.Tests.Unit;

public sealed class CircleWireFacts
{
    private static readonly DateTimeOffset At = new(2026, 10, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RoutesLiveUnderCircleV1()
    {
        Assert.Equal("/circle/v1/enroll", CircleRoutes.Enroll);
        Assert.Equal("/circle/v1/refresh", CircleRoutes.Refresh);
        Assert.Equal("/circle/v1/leave", CircleRoutes.Leave);
        Assert.Equal("/circle/v1/status", CircleRoutes.Status);
        Assert.Equal("/circle/v1/journal/{brainId}", CircleRoutes.Journal);
        Assert.Equal("/circle/v1/journal/{brainId}/snapshot", CircleRoutes.JournalSnapshot);
        Assert.Equal("/circle/v1/store", CircleRoutes.Store);
        Assert.Equal("/circle/v1/store/{publisher}/{name}/{version}", CircleRoutes.StorePackage);
        Assert.Equal("/circle/v1/files/{brainId}/{**path}", CircleRoutes.Files);
        Assert.Equal("X-Machine-Proof", CircleRoutes.MachineProofHeader);

        Assert.Equal("/circle/v1/models", DeviceRoutes.Models);
        Assert.Equal("/circle/v1/compute/models", DeviceRoutes.Catalog);
        Assert.Equal("/circle/v1/compute/chat", DeviceRoutes.Chat);
        Assert.Equal("/circle/v1/compute/capability", DeviceRoutes.ComputeCapability);
        Assert.Equal("/circle/v1/compute/nodes", DeviceRoutes.ComputeNodes);
        Assert.Equal(25, DeviceRoutes.WaitSeconds);
    }

    [Fact]
    public void TheOneTunnelHasOneSetOfRoutes()
    {
        Assert.Equal("/circle/v1/tunnel/next", DeviceRoutes.TunnelNext);
        Assert.Equal("/circle/v1/tunnel/{callId}/result", DeviceRoutes.TunnelResult);
        Assert.Equal("/circle/v1/tunnel/{callId}/stream", DeviceRoutes.TunnelStream);
        Assert.Equal("/circle/v1/tunnel/dispatch", DeviceRoutes.TunnelDispatch);
        Assert.Equal("/circle/v1/tunnel/c%201/result", DeviceRoutes.TunnelResultFor("c 1"));
        Assert.Equal("/circle/v1/tunnel/c%2F1/stream", DeviceRoutes.TunnelStreamFor("c/1"));

        Assert.Equal(
            ["chat", "sandbox", "engineering", "pc-resource"],
            [RemoteSynapseCapabilities.Chat, RemoteSynapseCapabilities.Sandbox, RemoteSynapseCapabilities.Engineering, RemoteSynapseCapabilities.PcResource]);
    }

    // The cloud mirrors these three records and pins the same golden strings; a change here is a wire break.
    [Fact]
    public void TheTunnelEnvelopeMatchesItsGoldenJson()
    {
        const string call = """{"callId":"c1","capability":"sandbox","payloadJson":"{}","streaming":true,"targetMachineId":"m1"}""";
        const string result = """{"callId":"c1","ok":true,"payloadJson":"{}","error":null}""";
        const string chunk = """{"callId":"c1","seq":3,"payloadJson":"{}","done":false,"error":null}""";

        Assert.Equal(call, JsonSerializer.Serialize(new RemoteSynapseCall("c1", "sandbox", "{}", Streaming: true, TargetMachineId: "m1"), DeviceWireJson.Default.RemoteSynapseCall));
        Assert.Equal(result, JsonSerializer.Serialize(new RemoteSynapseResult("c1", Ok: true, PayloadJson: "{}", Error: null), DeviceWireJson.Default.RemoteSynapseResult));
        Assert.Equal(chunk, JsonSerializer.Serialize(new RemoteSynapseChunk("c1", Seq: 3, PayloadJson: "{}", Done: false, Error: null), DeviceWireJson.Default.RemoteSynapseChunk));

        Assert.Equal(new RemoteSynapseCall("c1", "sandbox", "{}", true, "m1"), JsonSerializer.Deserialize(call, DeviceWireJson.Default.RemoteSynapseCall));
        Assert.Equal(new RemoteSynapseResult("c1", true, "{}", null), JsonSerializer.Deserialize(result, DeviceWireJson.Default.RemoteSynapseResult));
        Assert.Equal(new RemoteSynapseChunk("c1", 3, "{}", false, null), JsonSerializer.Deserialize(chunk, DeviceWireJson.Default.RemoteSynapseChunk));
    }

    // A payload rides as JSON text inside the envelope, so its own shape is untouched by the tunnel.
    [Fact]
    public void APayloadKeepsItsOwnJsonInsideTheEnvelope()
    {
        var job = new PcResourceRequest("res-1", "owner", ClientComputeConsentPolicy.ConsoleCapability, "run", "{\"command\":\"dir\"}", "proof", 30);
        var payload = JsonSerializer.Serialize(job, DeviceWireJson.Default.PcResourceRequest);
        var envelope = JsonSerializer.Serialize(new RemoteSynapseCall("res-1", RemoteSynapseCapabilities.PcResource, payload, Streaming: false), DeviceWireJson.Default.RemoteSynapseCall);

        var back = JsonSerializer.Deserialize(envelope, DeviceWireJson.Default.RemoteSynapseCall)!;
        Assert.Equal(payload, back.PayloadJson);
        Assert.Null(back.TargetMachineId);
        Assert.Equal(job, JsonSerializer.Deserialize(back.PayloadJson, DeviceWireJson.Default.PcResourceRequest));
        Assert.DoesNotContain('\n', envelope);
    }

    [Fact]
    public void ConcreteRoutesEscapeEverySegment()
    {
        Assert.Equal("/circle/v1/journal/b%201", CircleRoutes.JournalFor("b 1"));
        Assert.Equal("/circle/v1/journal/b1/snapshot", CircleRoutes.JournalSnapshotFor("b1"));
        Assert.Equal("/circle/v1/store/acme/notes/1.0.0", CircleRoutes.StorePackageFor("acme", "notes", "1.0.0"));
        Assert.Equal("/circle/v1/files/b1/docs/a%20b.txt", CircleRoutes.FilesFor("b1", "/docs//a b.txt"));
    }

    [Fact]
    public void EnrollResponseRoundTripsInCamelCase()
    {
        var response = new EnrollResponse("m1", "at", At, "rt", At.AddDays(30), new CircleInfo("c1", "Friends", "member"), PendingAccount: true,
            new CircleEndpoints("j", "s", "f"));
        var json = JsonSerializer.Serialize(response, DeviceWireJson.Default.EnrollResponse);
        Assert.Contains("\"machineCredentialId\":\"m1\"", json, StringComparison.Ordinal);
        Assert.Contains("\"pendingAccount\":true", json, StringComparison.Ordinal);
        Assert.Equal(response, JsonSerializer.Deserialize(json, DeviceWireJson.Default.EnrollResponse));
    }

    [Theory]
    [InlineData(EnrollErrorKind.Rejected, "rejected")]
    [InlineData(EnrollErrorKind.Expired, "expired")]
    [InlineData(EnrollErrorKind.RateLimited, "rate_limited")]
    public void EnrollErrorKindsAreSnakeCaseStrings(EnrollErrorKind kind, string wire)
    {
        var json = JsonSerializer.Serialize(new EnrollError(kind), DeviceWireJson.Default.EnrollError);
        Assert.Equal($$"""{"kind":"{{wire}}"}""", json);
        Assert.Equal(kind, JsonSerializer.Deserialize(json, DeviceWireJson.Default.EnrollError)!.Kind);
    }

    [Fact]
    public void RequestsAndStatusRoundTrip()
    {
        var enroll = new EnrollRequest("CODE-1", "spki", "machine", "Desk", "Windows 11");
        Assert.Equal(enroll, JsonSerializer.Deserialize(JsonSerializer.Serialize(enroll, DeviceWireJson.Default.EnrollRequest), DeviceWireJson.Default.EnrollRequest));
        Assert.Equal("""{"refreshToken":"rt"}""", JsonSerializer.Serialize(new RefreshRequest("rt"), DeviceWireJson.Default.RefreshRequest));
        var status = new CircleStatusResponse("c1", "Home", "owner", PendingAccount: false, Revoked: false, "m1");
        Assert.Equal(status, JsonSerializer.Deserialize(JsonSerializer.Serialize(status, DeviceWireJson.Default.CircleStatusResponse), DeviceWireJson.Default.CircleStatusResponse));
    }

    [Fact]
    public void ADeviceChatJobRoundTripsThroughTheContext()
    {
        var job = new DeviceChatJob(
            "job-1",
            "qwen2.5-coder:14b",
            [new DeviceMessage("system", "Be brief."), new DeviceMessage("user", "Say hi.")],
            0.2f,
            256,
            "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01");

        var json = JsonSerializer.Serialize(job, DeviceWireJson.Default.DeviceChatJob);
        var back = JsonSerializer.Deserialize(json, DeviceWireJson.Default.DeviceChatJob);

        Assert.NotNull(back);
        Assert.Equal((job.JobId, job.Model, job.Temperature, job.MaxOutputTokens, job.TraceParent),
            (back.JobId, back.Model, back.Temperature, back.MaxOutputTokens, back.TraceParent));
        Assert.Equal(job.Messages, back.Messages);

        var report = new ModelsReport("vlad-pc", [new AdvertisedModel("qwen2.5-coder:14b", "Qwen 2.5 Coder 14B", "qwen", Abilities.Text | Abilities.Tools)]);
        var reportBack = JsonSerializer.Deserialize(JsonSerializer.Serialize(report, DeviceWireJson.Default.ModelsReport), DeviceWireJson.Default.ModelsReport);
        Assert.NotNull(reportBack);
        Assert.Equal(report.DeviceName, reportBack.DeviceName);
        Assert.Equal(report.Models, reportBack.Models);
    }

    [Fact]
    public void ChunksAreOneLineEach()
    {
        DeviceChunk[] chunks =
        [
            new("hello\nworld\r\nline 2"),
            new(null, Done: true, InputTokens: 12, OutputTokens: 34),
            new(null, Done: true, Error: "not-ready"),
        ];

        foreach (var chunk in chunks)
        {
            var json = JsonSerializer.Serialize(chunk, DeviceWireJson.Default.DeviceChunk);
            Assert.DoesNotContain('\n', json);
            Assert.DoesNotContain('\r', json);
            Assert.Equal(chunk, JsonSerializer.Deserialize(json, DeviceWireJson.Default.DeviceChunk));
        }
    }
}
