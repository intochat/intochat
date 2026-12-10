using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using IntoChat.OS.Kernel.Sandbox;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Tests.Unit.Sandbox;

// The shared wire records serialize through the source-generated contexts with the camelCase shape both processes
// wrote before OS-42 (Web defaults over HTTP, nulls omitted on the --unit-host pipe). The golden strings pin that shape.
public sealed class SandboxEdgeJsonFacts
{
    [Fact]
    public void Acks_keep_their_wire_shape()
    {
        Assert.Equal(
            """{"forwarded":true,"signal":"app.ready"}""",
            JsonSerializer.Serialize(new SandboxEdgeEndpoints.EdgeSignalAck(true, "app.ready"), SandboxEdgeJsonContext.Default.EdgeSignalAck));
        Assert.Equal(
            """{"logged":true}""",
            JsonSerializer.Serialize(new SandboxEdgeEndpoints.EdgeLogAck(true), SandboxEdgeJsonContext.Default.EdgeLogAck));
    }

    [Fact]
    public void Invoke_response_matches_the_web_shape()
    {
        var response = new SandboxInvokeResponse("{}", "denied");

        Assert.Equal(
            JsonSerializer.Serialize(response, JsonSerializerOptions.Web),
            JsonSerializer.Serialize(response, SandboxWireJsonContext.Default.SandboxInvokeResponse));
    }

    [Fact]
    public void Requests_bind_from_the_worker_payload()
    {
        var invoke = JsonSerializer.Deserialize(
            """{"contract":"IInoFiles","method":"Write","slot":null,"argsJson":"[]"}""",
            SandboxWireJsonContext.Default.SandboxInvokeRequest);
        var log = JsonSerializer.Deserialize(
            """{"message":"hi","timestampUtc":"2026-01-02T03:04:05+00:00"}""",
            SandboxWireJsonContext.Default.SandboxLogRequest);
        var signal = JsonSerializer.Deserialize(
            """{"SignalName":"s","PayloadJson":"{}"}""",
            SandboxWireJsonContext.Default.SandboxSignalRequest);

        Assert.Equal(new SandboxInvokeRequest("IInoFiles", "Write", null, "[]"), invoke);
        Assert.Equal(new SandboxLogRequest("hi", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)), log);
        Assert.Equal(new SandboxSignalRequest("s", "{}"), signal);
    }

    [Fact]
    public void Worker_dtos_round_trip_with_web_wire_shape()
    {
        var deployReq = new DeployAppRequest("brain-1", "demo", "1.0.0", "sha256:abc", "AQID", "{}", "{\"k\":1}", "pipe://edge", "tok");
        var deployReqJson = JsonSerializer.Serialize(deployReq, SandboxWireJsonContext.Default.DeployAppRequest);
        Assert.Equal(JsonSerializer.Serialize(deployReq, JsonSerializerOptions.Web), deployReqJson);
        Assert.Equal(deployReq, JsonSerializer.Deserialize(deployReqJson, SandboxWireJsonContext.Default.DeployAppRequest));

        var deployResp = new DeployAppResponse(
            "brain-1", "demo", "1.0.0", "sha256:abc", "Demo", "Summary",
            [new SandboxCommandDescriptor("run", "Runs demo")], ["sig.a"], ["0 * * * *"], "{\"title\":\"Demo\"}", "{}");
        var deployRespJson = JsonSerializer.Serialize(deployResp, SandboxWireJsonContext.Default.DeployAppResponse);
        Assert.Equal(JsonSerializer.Serialize(deployResp, JsonSerializerOptions.Web), deployRespJson);
        var deployRespDecoded = JsonSerializer.Deserialize(deployRespJson, SandboxWireJsonContext.Default.DeployAppResponse);
        Assert.NotNull(deployRespDecoded);
        Assert.Equal("demo", deployRespDecoded.AppKey);
        Assert.Single(deployRespDecoded.Commands);
        Assert.Equal("run", deployRespDecoded.Commands[0].Name);

        var dispatchReq = new DispatchAppRequest("brain-1", "demo", "command", "run", "{\"x\":1}", "{}", null, "pipe://edge", "tok");
        var dispatchReqJson = JsonSerializer.Serialize(dispatchReq, SandboxWireJsonContext.Default.DispatchAppRequest);
        Assert.Equal(JsonSerializer.Serialize(dispatchReq, JsonSerializerOptions.Web), dispatchReqJson);
        Assert.Equal(dispatchReq, JsonSerializer.Deserialize(dispatchReqJson, SandboxWireJsonContext.Default.DispatchAppRequest));

        var dispatchResp = new DispatchAppResponse(true, "42", "{\"n\":1}", null, null);
        var dispatchRespJson = JsonSerializer.Serialize(dispatchResp, SandboxWireJsonContext.Default.DispatchAppResponse);
        Assert.Equal(JsonSerializer.Serialize(dispatchResp, JsonSerializerOptions.Web), dispatchRespJson);
        Assert.Equal(dispatchResp, JsonSerializer.Deserialize(dispatchRespJson, SandboxWireJsonContext.Default.DispatchAppResponse));

        var unloadReq = new UnloadAppRequest("brain-1", "demo");
        var unloadReqJson = JsonSerializer.Serialize(unloadReq, SandboxWireJsonContext.Default.UnloadAppRequest);
        Assert.Equal(unloadReq, JsonSerializer.Deserialize(unloadReqJson, SandboxWireJsonContext.Default.UnloadAppRequest));

        var unloadResp = new UnloadAppResponse(true, "brain-1", "demo");
        var unloadRespJson = JsonSerializer.Serialize(unloadResp, SandboxWireJsonContext.Default.UnloadAppResponse);
        Assert.Equal(unloadResp, JsonSerializer.Deserialize(unloadRespJson, SandboxWireJsonContext.Default.UnloadAppResponse));
    }

    [Fact]
    public void Unit_host_frames_omit_null_fields_and_round_trip()
    {
        var req = new UnitHostFrameRequest("frame-1", "ping");
        var reqJson = JsonSerializer.Serialize(req, UnitHostFrameJsonContext.Default.UnitHostFrameRequest);
        Assert.Equal("""{"id":"frame-1","op":"ping"}""", reqJson);

        var respJson = """{"id":"frame-1","ok":true,"processId":1234}""";
        var resp = JsonSerializer.Deserialize(respJson, UnitHostFrameJsonContext.Default.UnitHostFrameResponse);
        Assert.NotNull(resp);
        Assert.Equal("frame-1", resp.Id);
        Assert.True(resp.Ok);
        Assert.Equal(1234, resp.ProcessId);
    }

    private static readonly JsonSerializerOptions PipeReflection = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    [Fact]
    public void Http_wire_records_keep_their_golden_shape()
    {
        Golden(
            """{"brainId":"b","appKey":"a","version":"1","digest":"d","assemblyBase64":"AQID","stateJson":null,"settingsJson":null,"kernelUrl":null,"appToken":null}""",
            new DeployAppRequest("b", "a", "1", "d", "AQID"),
            SandboxWireJsonContext.Default.DeployAppRequest);
        Golden(
            """{"brainId":"b","appKey":"a","version":"1","digest":"d","title":"T","summary":"S","commands":[{"name":"run","description":"Runs"}],"signals":["s"],"schedules":[],"initialViewJson":null,"stateJson":null}""",
            new DeployAppResponse("b", "a", "1", "d", "T", "S", [new SandboxCommandDescriptor("run", "Runs")], ["s"], [], null),
            SandboxWireJsonContext.Default.DeployAppResponse);
        Golden(
            """{"brainId":"b","appKey":"a","kind":"command","name":null,"payloadJson":null,"stateJson":null,"settingsJson":null,"kernelUrl":null,"appToken":null}""",
            new DispatchAppRequest("b", "a", "command"),
            SandboxWireJsonContext.Default.DispatchAppRequest);
        Golden(
            """{"handled":false,"resultJson":null,"updatedStateJson":null,"updatedViewJson":null,"error":"boom"}""",
            new DispatchAppResponse(false, null, null, null, "boom"),
            SandboxWireJsonContext.Default.DispatchAppResponse);
        Golden("""{"brainId":"b","appKey":"a"}""", new UnloadAppRequest("b", "a"), SandboxWireJsonContext.Default.UnloadAppRequest);
        Golden("""{"unloaded":true,"brainId":"b","appKey":"a"}""", new UnloadAppResponse(true, "b", "a"), SandboxWireJsonContext.Default.UnloadAppResponse);
        Golden(
            """{"contract":"C","method":"M","slot":null,"argsJson":"[]"}""",
            new SandboxInvokeRequest("C", "M", null, "[]"),
            SandboxWireJsonContext.Default.SandboxInvokeRequest);
        Golden("""{"resultJson":"1","error":null}""", new SandboxInvokeResponse("1"), SandboxWireJsonContext.Default.SandboxInvokeResponse);
        Golden("""{"signalName":"s","payloadJson":"{}"}""", new SandboxSignalRequest("s", "{}"), SandboxWireJsonContext.Default.SandboxSignalRequest);
        Golden(
            """{"message":"hi","timestampUtc":"2026-01-02T03:04:05+00:00"}""",
            new SandboxLogRequest("hi", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)),
            SandboxWireJsonContext.Default.SandboxLogRequest);

        static void Golden<T>(string expected, T value, JsonTypeInfo<T> wire) => GoldenShape(expected, value, wire, JsonSerializerOptions.Web);
    }

    [Fact]
    public void Unit_host_frames_keep_their_golden_shape()
    {
        Golden(
            """{"id":"f","op":"deploy","deploy":{"brainId":"b","appKey":"a","version":"1","digest":"d","assemblyBase64":"AQID"}}""",
            new UnitHostFrameRequest("f", "deploy", Deploy: new DeployAppRequest("b", "a", "1", "d", "AQID")),
            UnitHostFrameJsonContext.Default.UnitHostFrameRequest);
        Golden(
            """{"id":"cb-1","op":"callback","ok":true,"statusCode":200,"invokeResult":{"resultJson":"1"}}""",
            new UnitHostFrameRequest("cb-1", "callback", Ok: true, StatusCode: 200, InvokeResult: new SandboxInvokeResponse("1")),
            UnitHostFrameJsonContext.Default.UnitHostFrameRequest);
        Golden(
            """{"id":"f","ok":true,"dispatch":{"handled":true,"resultJson":"42"},"processId":7}""",
            new UnitHostFrameResponse("f", true, Dispatch: new DispatchAppResponse(true, "42", null, null), ProcessId: 7),
            UnitHostFrameJsonContext.Default.UnitHostFrameResponse);
        Golden(
            """{"id":"cb-1","ok":true,"callbackKind":"invoke","brainId":"b","appKey":"a","appToken":"t","invoke":{"contract":"C","method":"M","argsJson":"[]"}}""",
            new UnitHostFrameResponse("cb-1", true, CallbackKind: "invoke", BrainId: "b", AppKey: "a", AppToken: "t", Invoke: new SandboxInvokeRequest("C", "M", null, "[]")),
            UnitHostFrameJsonContext.Default.UnitHostFrameResponse);
        Golden(
            """{"id":"cb-2","ok":true,"callbackKind":"signal","signal":{"signalName":"s","payloadJson":"{}"}}""",
            new UnitHostFrameResponse("cb-2", true, CallbackKind: "signal", Signal: new SandboxSignalRequest("s", "{}")),
            UnitHostFrameJsonContext.Default.UnitHostFrameResponse);

        static void Golden<T>(string expected, T value, JsonTypeInfo<T> wire) => GoldenShape(expected, value, wire, PipeReflection);
    }

    // The shared context, the reflection options each side used before the shared context, and a round trip all agree.
    private static void GoldenShape<T>(string expected, T value, JsonTypeInfo<T> wire, JsonSerializerOptions reflection)
    {
        Assert.Equal(expected, JsonSerializer.Serialize(value, wire));
        Assert.Equal(expected, JsonSerializer.Serialize(value, reflection));
        var decoded = JsonSerializer.Deserialize(expected, wire);
        Assert.NotNull(decoded);
        Assert.Equal(expected, JsonSerializer.Serialize(decoded, wire));
    }
}
