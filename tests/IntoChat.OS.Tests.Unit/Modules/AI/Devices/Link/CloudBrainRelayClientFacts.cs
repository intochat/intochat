using IntoChat.OS.Modules.Apps.Flows;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Testing;
using IntoChat.OS.Kernel.Platform;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.External;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Modules.Devices.Tests.Unit.Link;

public sealed class CloudBrainRelayClientFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UnconfiguredPrecedenceUnavailableStatusesRefusedStreamAndTimeoutsBehaveAsSpecified()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        using var serviceKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var signer = CreateSigner(serviceKey, "https://hosted-service.test/", clock);

        using (var root = new TempDirectory("intochat-brain-relay-unconfigured-"))
        {
            var creds = new DeviceCredentials(new PlaintextProtector(), Path.Combine(root.Path, "devices", "link.bin"));
            using var h = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
            using var http = new HttpClient(h);
            var client = new CloudBrainRelayClient(http, new CloudClient(http, creds, clock), creds, signer: null);
            Assert.False(await client.IsConfiguredAsync(Ct));
            Assert.Equal("relay-unconfigured", (await Assert.ThrowsAsync<DeviceUnavailableException>(() => client.BrainModelsAsync("ada", Ct))).Message);
        }

        // DeviceLink precedence and ServiceAssertion fallback on revoke
        using (var root = new TempDirectory("intochat-brain-relay-precedence-"))
        {
            var creds = new DeviceCredentials(new PlaintextProtector(), Path.Combine(root.Path, "devices", "link.bin"));
            using var deviceKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            await creds.Write(new LinkSecrets(new Uri("https://device-link.test/"), "cred-1", "device-access-token", clock.GetUtcNow().AddHours(1), "device-refresh-token", clock.GetUtcNow().AddDays(30), deviceKey.ExportPkcs8PrivateKey()), Ct);
            using var h = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new BrainComputeNodesResponse("ada", []), DeviceWireJson.Default.BrainComputeNodesResponse), Encoding.UTF8, "application/json"),
            }));
            using var http = new HttpClient(h);
            var client = new CloudBrainRelayClient(http, new CloudClient(http, creds, clock), creds, signer);
            Assert.NotNull(await client.BrainComputeNodesAsync("ada", Ct));
            Assert.Equal(("Bearer", "device-access-token"), (h.Requests[0].AuthScheme, h.Requests[0].AuthParameter));

            await creds.Revoke(Ct);
            Assert.NotNull(await client.BrainComputeNodesAsync("ada", Ct));
            Assert.Equal(ServiceAssertion.Scheme, h.Requests[1].AuthScheme);
        }

        // Unavailable HTTP status mappings across lanes & BrainComputeNodes
        using (var root = new TempDirectory("intochat-brain-relay-status-"))
        {
            var creds = new DeviceCredentials(new PlaintextProtector(), Path.Combine(root.Path, "devices", "link.bin"));
            foreach (var status in new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound, HttpStatusCode.Gone, HttpStatusCode.ServiceUnavailable, HttpStatusCode.GatewayTimeout })
            {
                using var h = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(status)));
                using var http = new HttpClient(h);
                var client = new CloudBrainRelayClient(http, new CloudClient(http, creds, clock), creds, signer);
                var transport = new RelayConnectedComputeTransport(client, client);
                var brain = new BrainId("ada");
                Assert.Null(await transport.ExecuteAsync(ComputeLanes.Sandbox, brain, Node("pc-1"), new ConnectedSandboxRequest("job-1", "ada", "app", "1.0", "sha256:x", "AQID", "run", "{}", null, null, "https://k", "tok", []), Ct));
                Assert.Null(await transport.ExecuteAsync(ComputeLanes.Folders, brain, Node("pc-1"), new PcResourceRequest("job-2", "ada", ClientComputeConsentPolicy.WindowsFolderGatewayCapability, "list", "{}"), Ct));
                Assert.Null(await transport.ExecuteAsync(EngineeringComputeLanes.Engineering, brain, Node("pc-1"), new ConnectedEngineeringRequest("job-3", "ada", "run-3", "os", "goal"), Ct));
                var unary = await Assert.ThrowsAsync<DeviceUnavailableException>(() => client.Call(brain, new RemoteSynapseCall("c-1", RemoteSynapseCapabilities.Sandbox, "{}", false, "pc-1"), null, Ct));
                Assert.Equal($"relay-{(int)status}", unary.Message);
            }
            foreach (var status in new[] { HttpStatusCode.NotFound, HttpStatusCode.NotImplemented })
            {
                using var h = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(status)));
                using var http = new HttpClient(h);
                Assert.Null(await new CloudBrainRelayClient(http, new CloudClient(http, creds, clock), creds, signer).BrainComputeNodesAsync("ada", Ct));
            }

            // Refused stream -> terminal chunk & null transport
            using (var h = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new RemoteSynapseResult("c-9", false, null, "pickup-timeout"), DeviceWireJson.Default.RemoteSynapseResult), Encoding.UTF8, "application/json"),
            })))
            {
                using var http = new HttpClient(h);
                var client = new CloudBrainRelayClient(http, new CloudClient(http, creds, clock), creds, signer);
                var chunks = new List<RemoteSynapseChunk>();
                await foreach (var c in client.Stream(new BrainId("ada"), new RemoteSynapseCall("c-9", RemoteSynapseCapabilities.Engineering, "{}", true, "pc-1"), Ct)) { chunks.Add(c); }
                Assert.Equal((true, "pickup-timeout"), (Assert.Single(chunks).Done, chunks[0].Error));
                Assert.Null(await new RelayConnectedComputeTransport(client, client).ExecuteAsync(EngineeringComputeLanes.Engineering, new BrainId("ada"), Node("pc-1"), new ConnectedEngineeringRequest("job-9", "ada", "run-9", "os", "goal"), Ct));
            }

            // AvailabilityTimeoutMs + ReachWithin header-only bounding
            using (var h = new RecordingHandler(async (_, ct) => { await Task.Delay(TimeSpan.FromSeconds(10), ct); return new HttpResponseMessage(HttpStatusCode.OK); }))
            {
                using var http = new HttpClient(h);
                var client = new CloudBrainRelayClient(http, new CloudClient(http, creds, clock), creds, signer);
                var opts = new StaticOptions(new DevicesOptions { Compute = new ComputeCapabilityOptions { AvailabilityTimeoutMs = 40 } });
                Assert.Null(await new RelayConnectedComputeTransport(client, client, opts).ExecuteAsync(ComputeLanes.Sandbox, new BrainId("ada"), Node("pc-1"), new ConnectedSandboxRequest("job-to", "ada", "app", "1.0", "sha256:x", "AQID", "run", "{}", null, null, "https://k", "tok", []), Ct));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.Call(new BrainId("ada"), new RemoteSynapseCall("c-hang", RemoteSynapseCapabilities.Sandbox, "{}", false, "pc-1"), TimeSpan.FromMilliseconds(40), Ct));
            }

            var answer = Encoding.UTF8.GetBytes("  " + JsonSerializer.Serialize(new RemoteSynapseResult("c-slow", true, "{}", null), DeviceWireJson.Default.RemoteSynapseResult));
            using (var h = new RecordingHandler(_ =>
            {
                var content = new StreamContent(new SlowStream(answer, TimeSpan.FromMilliseconds(150)));
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            }))
            {
                using var http = new HttpClient(h);
                var slowRes = await new CloudBrainRelayClient(http, new CloudClient(http, creds, clock), creds, signer)
                    .Call(new BrainId("ada"), new RemoteSynapseCall("c-slow", RemoteSynapseCapabilities.Sandbox, "{}", false, "pc-1"), TimeSpan.FromMilliseconds(40), Ct);
                Assert.True(slowRes.Ok);
            }
        }
    }

    [Fact]
    public async Task EveryLaneDispatchesOneTunnelCallSignedForTheBrainWithItsPayloadUnchanged()
    {
        using var root = new TempDirectory("intochat-brain-relay-tunnel-");
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        var credentials = new DeviceCredentials(new PlaintextProtector(), Path.Combine(root.Path, "devices", "link.bin"));
        using var serviceKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var signer = CreateSigner(serviceKey, "https://hosted-service.test/", clock);
        var calls = new List<RemoteSynapseCall>();

        using var handler = new RecordingHandler(async (request, ct) =>
        {
            var call = JsonSerializer.Deserialize(await request.Content!.ReadAsStringAsync(ct), DeviceWireJson.Default.RemoteSynapseCall)!;
            lock (calls)
            {
                calls.Add(call);
            }

            if (!call.Streaming)
            {
                var payload = call.Capability == RemoteSynapseCapabilities.Sandbox
                    ? JsonSerializer.Serialize(new ConnectedSandboxResponse(true, "{\"v\":1}", null, null), DeviceWireJson.Default.ConnectedSandboxResponse)
                    : JsonSerializer.Serialize(new PcResourceResponse(true, "{\"entries\":[]}"), DeviceWireJson.Default.PcResourceResponse);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new RemoteSynapseResult(call.CallId, true, payload, null), DeviceWireJson.Default.RemoteSynapseResult),
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            var progress = JsonSerializer.Serialize(new EngineeringStreamChunk(Stage: "build"), EngineeringWireJson.Default.EngineeringStreamChunk);
            var done = JsonSerializer.Serialize(
                new EngineeringStreamChunk(Done: true, Result: new ConnectedEngineeringResponse(true, "run-3", SummaryText: "ok")),
                EngineeringWireJson.Default.EngineeringStreamChunk);
            var ndjson = string.Join('\n',
                JsonSerializer.Serialize(new RemoteSynapseChunk(call.CallId, 0, progress, false, null), DeviceWireJson.Default.RemoteSynapseChunk),
                JsonSerializer.Serialize(new RemoteSynapseChunk(call.CallId, 1, done, true, null), DeviceWireJson.Default.RemoteSynapseChunk)) + "\n";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ndjson, Encoding.UTF8, "application/x-ndjson"),
            };
        });
        using var http = new HttpClient(handler);
        var client = new CloudBrainRelayClient(http, new CloudClient(http, credentials, clock), credentials, signer);
        var transport = new RelayConnectedComputeTransport(client, client);
        var brain = new BrainId("ada");
        var sandboxRequest = new ConnectedSandboxRequest("job-1", "ada", "app", "1.0", "sha256:x", "AQID", "run", "{}", null, null, "https://k", "tok", []);
        var resourceRequest = new PcResourceRequest("job-2", "ada", ClientComputeConsentPolicy.WindowsFolderGatewayCapability, "list", "{}");
        var engineeringRequest = new ConnectedEngineeringRequest("job-3", "ada", "run-3", "os", "goal");
        var progressSeen = new List<string?>();

        var sandbox = await transport.ExecuteAsync(ComputeLanes.Sandbox, brain, Node("pc-1"), sandboxRequest, Ct);
        var resource = await transport.ExecuteAsync(ComputeLanes.Folders, brain, Node("pc-2"), resourceRequest, Ct);
        var engineering = await transport.ExecuteAsync(
            EngineeringComputeLanes.EngineeringReportingTo(chunk =>
            {
                progressSeen.Add(chunk.Stage);
                return Task.CompletedTask;
            }),
            brain,
            Node("pc-3"),
            engineeringRequest,
            Ct);

        Assert.Equal("{\"v\":1}", sandbox!.ResultJson);
        Assert.Equal("{\"entries\":[]}", resource!.ResultJson);
        Assert.Equal("ok", engineering!.SummaryText);
        Assert.Equal(["build", null], progressSeen);

        Assert.Equal(
            [(RemoteSynapseCapabilities.Sandbox, false, "pc-1"), (RemoteSynapseCapabilities.PcResource, false, "pc-2"), (RemoteSynapseCapabilities.Engineering, true, "pc-3")],
            calls.Select(static c => (c.Capability, c.Streaming, c.TargetMachineId!)));
        Assert.Equal(JsonSerializer.Serialize(sandboxRequest, DeviceWireJson.Default.ConnectedSandboxRequest), calls[0].PayloadJson);
        Assert.Equal(JsonSerializer.Serialize(resourceRequest, DeviceWireJson.Default.PcResourceRequest), calls[1].PayloadJson);
        Assert.Equal(JsonSerializer.Serialize(engineeringRequest, EngineeringWireJson.Default.ConnectedEngineeringRequest), calls[2].PayloadJson);
        Assert.Equal(3, calls.Select(static c => c.CallId).Distinct(StringComparer.Ordinal).Count());

        Assert.All(handler.Requests, request =>
        {
            Assert.Equal("https://hosted-service.test" + DeviceRoutes.TunnelDispatch, request.Uri.AbsoluteUri);
            Assert.Equal(ServiceAssertion.Scheme, request.AuthScheme);
            var verified = ServiceAssertion.Verify(
                request.AuthParameter,
                issuer => issuer == "os.test.intochat.io" ? (serviceKey, "https://hosted-service.test") : null,
                clock);
            Assert.Equal("ada", verified!.Subject);
            Assert.Equal(CloudBrainRelayClient.ComputeDispatchPurpose, verified.Purpose);
        });
    }


    private sealed class SlowStream(byte[] bytes, TimeSpan firstReadDelay) : Stream
    {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => bytes.Length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position == 0)
            {
                await Task.Delay(firstReadDelay, cancellationToken);
            }

            var count = Math.Min(buffer.Length, bytes.Length - _position);
            bytes.AsMemory(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }
    }

    private static ConnectedComputeNode Node(string machineId) => new(
        BrainId: "ada",
        MachineId: machineId,
        DeviceName: machineId,
        ConsentMode: ComputeConsentMode.ExplicitToggle,
        SandboxReady: true,
        SandboxRuntime: "unit-host",
        Status: ComputeNodeStatus.Online,
        LastHeartbeatAt: DateTimeOffset.UnixEpoch);

    private sealed class StaticOptions(DevicesOptions value) : IOptionsMonitor<DevicesOptions>
    {
        public DevicesOptions CurrentValue => value;
        public DevicesOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<DevicesOptions, string?> listener) => null;
    }

    [Fact]
    public async Task SharedSignerPreservesKernelRelayServiceAssertionFirstAndBearerFallbackSemantics()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        using var serviceKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var signer = CreateSigner(serviceKey, "https://relay.test/", clock);

        // 1. ServiceAssertion wins when signer is configured and brainId is present.
        using (var request = new HttpRequestMessage(HttpMethod.Post, new Uri("https://relay.test/circle/v1/brains/send"))
        {
            Content = new StringContent("""{"hello":"world"}""", Encoding.UTF8, "application/json"),
        })
        {
            await CloudRelayRequestSigner.AuthorizeServiceOrBearerAsync(
                request,
                signer,
                brainId: "alice",
                purpose: KernelBrainRelayClientProvider.RelayPurpose,
                bearerToken: "fallback-bearer",
                machineProofFactory: static (_, _, _) => ValueTask.FromResult<string?>("should-not-be-used"),
                ct: Ct);

            Assert.Equal(ServiceAssertion.Scheme, request.Headers.Authorization?.Scheme);
            Assert.False(request.Headers.Contains(CircleRoutes.MachineProofHeader));
            var verified = ServiceAssertion.Verify(
                request.Headers.Authorization?.Parameter,
                issuer => issuer == "os.test.intochat.io" ? (serviceKey, "https://relay.test") : null,
                clock);
            Assert.NotNull(verified);
            Assert.Equal("alice", verified!.Subject);
            Assert.Equal(KernelBrainRelayClientProvider.RelayPurpose, verified.Purpose);
        }

        // 2. Falls back to Bearer + X-Machine-Proof when brainId is missing or signer is null.
        using (var request = new HttpRequestMessage(HttpMethod.Post, new Uri("https://relay.test/circle/v1/brains/send"))
        {
            Content = new StringContent("""{"hello":"world"}""", Encoding.UTF8, "application/json"),
        })
        {
            byte[]? capturedBody = null;
            await CloudRelayRequestSigner.AuthorizeServiceOrBearerAsync(
                request,
                signer,
                brainId: null,
                purpose: KernelBrainRelayClientProvider.RelayPurpose,
                bearerToken: "desktop-bearer",
                machineProofFactory: (_, body, _) =>
                {
                    capturedBody = body;
                    return ValueTask.FromResult<string?>("machine-proof-token");
                },
                ct: Ct);

            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("desktop-bearer", request.Headers.Authorization?.Parameter);
            Assert.Equal("machine-proof-token", Assert.Single(request.Headers.GetValues(CircleRoutes.MachineProofHeader)));
            Assert.Equal("""{"hello":"world"}""", Encoding.UTF8.GetString(capturedBody!));
        }
    }

    private static ServiceAssertionSigner CreateSigner(ECDsa key, string serviceUrl, TimeProvider clock)
        => new(
            Options.Create(new AuthOptions
            {
                ServiceSigner = new ServiceSignerOptions
                {
                    Issuer = "os.test.intochat.io",
                    Audience = serviceUrl.TrimEnd('/'),
                    ServiceUrl = serviceUrl,
                    PrivateKey = Convert.ToBase64String(key.ExportPkcs8PrivateKey()),
                },
            }),
            clock);

    private sealed record RecordedRequest(Uri Uri, string? AuthScheme, string? AuthParameter, string MachineProof);

    private sealed class RecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public RecordingHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond)
            : this((req, _) => respond(req))
        {
        }

        public List<RecordedRequest> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var proof = request.Headers.TryGetValues(CircleRoutes.MachineProofHeader, out var values) ? values.Single() : string.Empty;
            Requests.Add(new RecordedRequest(request.RequestUri!, request.Headers.Authorization?.Scheme, request.Headers.Authorization?.Parameter, proof));
            return respond(request, cancellationToken);
        }
    }

    private sealed class PlaintextProtector : IMachineKeyProtector
    {
        public byte[] Protect(byte[] key) => key;
        public byte[] Unprotect(byte[] stored) => stored;
    }
}
