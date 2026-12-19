using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Testing;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Kernel;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Kernel.Composition.Machine;
using IntoChat.OS.Kernel.Platform.Proto;
using ProtoCallRequest = IntoChat.OS.Kernel.Platform.Proto.CallRequest;
using IntoChat.OS.Kernel.Sandbox;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Sandbox;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Tests.Integration.Security;

public sealed class UnixSocketEdgeFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task KernelServesNeuronsGrpcAndRejectsMissingPresenceOrForgedForwardingHeadersAndIsolatesSandboxEdgeUds()
    {
        await using var harness = await SovereignUnixHarness.StartAsync(Ct);

        var nativeGrpcSocketPath = KernelHost.DeriveNativeGrpcSocketPath(harness.OwnerSocketPath);

        // 1. Missing presence proof on Owner UDS (native HTTP/2 h2c) -> Unauthenticated
        using var unauthenticatedChannel = CreateUnixGrpcChannel(nativeGrpcSocketPath);
        var unauthenticatedClient = new Neurons.NeuronsClient(unauthenticatedChannel);
        var unauthEx = await Assert.ThrowsAsync<RpcException>(() =>
            unauthenticatedClient.CallAsync(
                new ProtoCallRequest
                {
                    BrainId = harness.Scope,
                    Contract = typeof(IMemory).FullName,
                    Key = $"{harness.Scope}/{IMemory.DefaultKey}",
                    Method = nameof(IMemory.Read),
                    Arguments = ByteString.CopyFromUtf8("[]"),
                },
                cancellationToken: Ct).ResponseAsync);
        Assert.True(unauthEx.StatusCode == StatusCode.Unauthenticated, $"Expected Unauthenticated, got {unauthEx.StatusCode}: {unauthEx.Status.Detail}");

        // 2. Valid per-boot PresenceProof on Owner UDS -> Unary Call, ReadState, and streaming StreamBrainActivity succeed over native HTTP/2 UDS!
        using var ownerChannel = CreateUnixGrpcChannel(nativeGrpcSocketPath);
        var ownerClient = new Neurons.NeuronsClient(ownerChannel);
        var presenceHeaders = new Metadata
        {
            { PresenceProof.HeaderName, harness.PresenceToken },
        };

        var callReply = await ownerClient.CallAsync(
            new ProtoCallRequest
            {
                BrainId = harness.Scope,
                Contract = typeof(IMemory).FullName,
                Key = $"{harness.Scope}/{IMemory.DefaultKey}",
                Method = nameof(IMemory.Read),
                Arguments = ByteString.CopyFromUtf8("[]"),
            },
            headers: presenceHeaders,
            cancellationToken: Ct).ResponseAsync;
        Assert.False(callReply.Result.IsEmpty);
        Assert.Contains("episodes", callReply.Result.ToStringUtf8(), StringComparison.OrdinalIgnoreCase);

        var stateReply = await ownerClient.ReadStateAsync(
            new NeuronStateRequest
            {
                BrainId = harness.Scope,
                Contract = typeof(IMemory).FullName,
                Key = $"{harness.Scope}/{IMemory.DefaultKey}",
            },
            headers: presenceHeaders,
            cancellationToken: Ct).ResponseAsync;
        Assert.NotNull(stateReply);

        using (var streamCts = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            streamCts.CancelAfter(TimeSpan.FromSeconds(5));
            using var activityCall = ownerClient.StreamBrainActivity(
                new StreamBrainActivityRequest { BrainId = harness.Scope },
                headers: presenceHeaders,
                cancellationToken: streamCts.Token);
            Assert.True(await activityCall.ResponseStream.MoveNext(streamCts.Token));
            Assert.NotNull(activityCall.ResponseStream.Current);
        }

        // 3. Forged X-Forwarded-For on Owner UDS -> PresenceProof rejected (401 Unauthorized)
        using (var forgedReq = new HttpRequestMessage(HttpMethod.Get, $"/brains/{harness.Scope}/grants"))
        {
            forgedReq.Headers.TryAddWithoutValidation(PresenceProof.HeaderName, harness.PresenceToken);
            forgedReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.99");
            using var forgedRes = await harness.OwnerHttpClient.SendAsync(forgedReq, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, forgedRes.StatusCode);
        }

        // 4. Sandbox edge.sock route isolation: Owner /health, /brains/*, and gRPC routes return 404 on edge.sock,
        // while /edge/sandbox/* succeeds ONLY with a valid AppToken!
        using (var edgeBrainReq = new HttpRequestMessage(HttpMethod.Get, $"/brains/{harness.Scope}/grants"))
        {
            edgeBrainReq.Headers.TryAddWithoutValidation(PresenceProof.HeaderName, harness.PresenceToken);
            using var edgeBrainRes = await harness.EdgeHttpClient.SendAsync(edgeBrainReq, Ct);
            Assert.Equal(HttpStatusCode.NotFound, edgeBrainRes.StatusCode);
        }

        using (var edgeHealthRes = await harness.EdgeHttpClient.GetAsync("/health", Ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, edgeHealthRes.StatusCode);
        }

        using (var edgeMissingTokenRes = await harness.EdgeHttpClient.PostAsJsonAsync(
            "/edge/sandbox/logs",
            new SandboxLogRequest("probe", TimeProvider.System.GetUtcNow()),
            Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, edgeMissingTokenRes.StatusCode);
        }

        var tokens = harness.KernelServices.GetRequiredService<AppTokenService>();
        var validAppToken = tokens.Issue(harness.Scope, "uds-probe-app");
        using (var edgeLogReq = new HttpRequestMessage(HttpMethod.Post, "/edge/sandbox/logs")
        {
            Content = JsonContent.Create(new SandboxLogRequest("uds-edge-verified", TimeProvider.System.GetUtcNow())),
        })
        {
            edgeLogReq.Headers.TryAddWithoutValidation("X-App-Token", validAppToken);
            edgeLogReq.Headers.TryAddWithoutValidation("X-Brain-Id", harness.Scope);
            edgeLogReq.Headers.TryAddWithoutValidation("X-App-Key", "uds-probe-app");
            using var edgeLogRes = await harness.EdgeHttpClient.SendAsync(edgeLogReq, Ct);
            Assert.Equal(HttpStatusCode.OK, edgeLogRes.StatusCode);
        }

        // 5. End-to-end Sandbox deploy & signal dispatch entirely over Unix Domain Sockets (worker.sock + edge.sock, zero TCP)!
        var bridge = harness.KernelServices.GetRequiredService<ISandboxRuntimeBridge>();
        var executor = Assert.IsAssignableFrom<IBehaviorSandboxExecutor>(bridge);

        const string udsBehaviorCode = """
            using IntoChat.OS.Modules.AI.Memory;

            var memory = Brain.Get<IMemory>();
            await foreach (var ev in Brain.On<UdsMemorySignal>(ct: ct))
            {
                await memory.CaptureEpisode("uds-sandbox", ev.Signal.Note, importance: 9);
            }

            [Signal("uds.memory.signal")]
            public sealed record UdsMemorySignal(string Note) : Signal;
            """;

        var compiled = AppPackageCompiler.Shared.CompileBehaviorScript("uds-behavior", udsBehaviorCode);
        Assert.True(compiled.Succeeded, string.Join("\n", compiled.Errors));

        var grant = Grant.Tuple(
            $"brain:{harness.Scope}",
            "app:script.uds-behavior",
            $"ai.memory/{harness.Scope}/*",
            GrantRelations.Run) with
        { Id = "grant-uds-memory" };
        using (var grantReq = new HttpRequestMessage(HttpMethod.Post, $"/brains/{harness.Scope}/grants")
        {
            Content = JsonContent.Create(grant),
        })
        {
            grantReq.Headers.TryAddWithoutValidation(PresenceProof.HeaderName, harness.PresenceToken);
            using var grantRes = await harness.OwnerHttpClient.SendAsync(grantReq, Ct);
            Assert.Equal(HttpStatusCode.OK, grantRes.StatusCode);
        }

        var deploy = await executor.DeployBehaviorAsync(
            new BrainId(harness.Scope),
            "uds-behavior",
            compiled.Capabilities.Sha256,
            compiled.AssemblyBytes,
            compiled.Capabilities.ScopedContracts,
            compiled.Capabilities.SubscribedSignals,
            Ct);
        Assert.True(deploy.Succeeded, deploy.Error);

        try
        {
            var dispatch = await executor.DispatchBehaviorSignalAsync(
                harness.Scope,
                "uds-behavior",
                "uds.memory.signal",
                "{\"note\":\"Recorded over pure Unix Domain Sockets\"}",
                Ct);
            Assert.True(dispatch.Handled, dispatch.Error);
            Assert.Null(dispatch.Error);

            var edge = harness.KernelServices.GetRequiredService<EdgeAuthority>();
            MemorySnapshot snapshot;
            using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, new BrainId(harness.Scope))))
            {
                var memory = SiloNeurons.Get<IMemory>(
                    harness.KernelServices,
                    new NeuronId(new BrainId(harness.Scope), "ai.memory", IMemory.DefaultKey));
                snapshot = await memory.Read();
            }

            var episode = Assert.Single(snapshot.Episodes, static e => e.Agent == "uds-sandbox");
            Assert.Equal("Recorded over pure Unix Domain Sockets", episode.Summary);
        }
        finally
        {
            await executor.UnloadBehaviorAsync(harness.Scope, "uds-behavior", Ct);
        }
    }

    private static GrpcChannel CreateUnixGrpcChannel(string socketPath)
    {
        var handler = UnixSocketReadinessProbe.CreateUnixSocketsHttpHandler(socketPath);
        return GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions
        {
            HttpClient = new HttpClient(handler, disposeHandler: true)
            {
                DefaultRequestVersion = HttpVersion.Version20,
                DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
            },
            DisposeHttpClient = true,
        });
    }

    private sealed class SovereignUnixHarness : IAsyncDisposable
    {
        private readonly WebApplication _sandboxApp;
        private readonly WebApplication _kernelApp;
        private readonly PortLease _ports;
        private readonly string _shortRootDir;

        private SovereignUnixHarness(
            WebApplication sandboxApp,
            WebApplication kernelApp,
            HttpClient ownerHttpClient,
            HttpClient edgeHttpClient,
            string ownerSocketPath,
            string edgeSocketPath,
            string presenceToken,
            string scope,
            PortLease ports,
            string shortRootDir)
        {
            _sandboxApp = sandboxApp;
            _kernelApp = kernelApp;
            OwnerHttpClient = ownerHttpClient;
            EdgeHttpClient = edgeHttpClient;
            OwnerSocketPath = ownerSocketPath;
            EdgeSocketPath = edgeSocketPath;
            PresenceToken = presenceToken;
            Scope = scope;
            _ports = ports;
            _shortRootDir = shortRootDir;
        }

        public HttpClient OwnerHttpClient { get; }
        public HttpClient EdgeHttpClient { get; }
        public string OwnerSocketPath { get; }
        public string EdgeSocketPath { get; }
        public string PresenceToken { get; }
        public string Scope { get; }
        public IServiceProvider KernelServices => _kernelApp.Services;

        public static async Task<SovereignUnixHarness> StartAsync(CancellationToken ct)
        {
            // Keep UDS paths well below sockaddr_un 108-byte sun_path limit on both Windows and Linux.
            var shortId = Guid.NewGuid().ToString("N")[..8];
            var shortRootDir = Path.Combine(Path.GetTempPath(), "ic-uds-" + shortId);
            Directory.CreateDirectory(shortRootDir);

            var ownerSocketPath = Path.Combine(shortRootDir, "n.sock");
            var edgeSocketPath = Path.Combine(shortRootDir, "e.sock");
            var workerSocketPath = Path.Combine(shortRootDir, "w.sock");
            var homeDir = Path.Combine(shortRootDir, "home");
            Directory.CreateDirectory(homeDir);

            var enrollKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            var signingMaterial = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var ports = PortReservation.ReservePair();

            WebApplication? sandboxApp = null;
            WebApplication? kernelApp = null;
            HttpClient? ownerHttpClient = null;
            HttpClient? edgeHttpClient = null;

            try
            {
                sandboxApp = await StartUnixSandboxWorkerAsync(workerSocketPath, edgeSocketPath, enrollKey, ct);
                var workerUdsUri = UnixSocketReadinessProbe.ToUnixUri(workerSocketPath);

                var kernelBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    EnvironmentName = "Development",
                    ApplicationName = typeof(OperatingSystemModules).Assembly.GetName().Name,
                    ContentRootPath = Path.GetTempPath(),
                });
                kernelBuilder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");

                var sandboxSection = ModuleConfiguration.ModuleOptionsSection(SandboxOptions.SectionName);
                var config = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                {
                    [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologySovereign,
                    [IntoChatOSNames.BootModeKey] = "ephemeral",
                    [IntoChatOSNames.CustodyConfigurationKey] = "EphemeralRam",
                    [IntoChatOSNames.SocketPathKey] = ownerSocketPath,
                    [IntoChatOSNames.HomeKey] = homeDir,
                    [MachineHosting.IdFileKey] = Path.Combine(homeDir, "machine-id"),
                    [IntoChatOSNames.ShellEnabledKey] = "false",
                    [IntoChatOSNames.FrontEnabledKey] = "false",
                    [AuthKeys.Posture] = "Open",
                    [TopologyContext.SiloPortKey] = ports.SiloPort.ToString(CultureInfo.InvariantCulture),
                    [$"{sandboxSection}:Url"] = workerUdsUri,
                    [$"{sandboxSection}:EdgeUnixSocketPath"] = edgeSocketPath,
                    [$"{sandboxSection}:EnrollKey"] = enrollKey,
                    [$"{sandboxSection}:TokenSigningMaterial"] = signingMaterial,
                };
                kernelBuilder.Configuration.AddInMemoryCollection(config);

                LocalRunDefaults.Apply(kernelBuilder.Configuration);
                KernelHost.ConfigureSovereignUnixSocketKestrel(kernelBuilder, IntoChatOSNames.TopologySovereign);
                OsModule[] modules = [.. OperatingSystemModules.InProcessModules];
                kernelBuilder.AddIntoChatOSServer(server => server.AddOperatingSystem(modules));

                kernelApp = kernelBuilder.Build();
                kernelApp.MapIntoChatOSServer();
                await kernelApp.StartAsync(ct);

                Assert.True(await UnixSocketReadinessProbe.WaitUntilListeningAsync(ownerSocketPath, TimeSpan.FromSeconds(10), ct));
                Assert.True(await UnixSocketReadinessProbe.WaitUntilListeningAsync(edgeSocketPath, TimeSpan.FromSeconds(10), ct));

                ownerHttpClient = UnixSocketReadinessProbe.CreateUnixHttpClient(ownerSocketPath);
                ownerHttpClient.BaseAddress = new Uri("http://localhost", UriKind.Absolute);

                edgeHttpClient = UnixSocketReadinessProbe.CreateUnixHttpClient(edgeSocketPath);
                edgeHttpClient.BaseAddress = new Uri("http://localhost", UriKind.Absolute);

                var presenceToken = kernelApp.Services.GetRequiredService<IPresenceProof>().Token;
                var scope = DigitalBrain.Brains.BrainScope.Create(AccountSession.DefaultLogin, AccountSession.DefaultLogin).Id;

                await AsyncWait.EventuallyAsync(
                    async () =>
                    {
                        try
                        {
                            using var readyRes = await ownerHttpClient.GetAsync("/ready", ct);
                            return readyRes.IsSuccessStatusCode;
                        }
                        catch (HttpRequestException)
                        {
                            return false;
                        }
                    },
                    timeout: TimeSpan.FromSeconds(30),
                    message: "Sovereign UDS Kernel server did not become ready within 30 seconds.",
                    ct: ct);

                return new SovereignUnixHarness(
                    sandboxApp,
                    kernelApp,
                    ownerHttpClient,
                    edgeHttpClient,
                    ownerSocketPath,
                    edgeSocketPath,
                    presenceToken,
                    scope,
                    ports,
                    shortRootDir);
            }
            catch
            {
                ownerHttpClient?.Dispose();
                edgeHttpClient?.Dispose();
                if (kernelApp is not null) { await kernelApp.DisposeAsync(); }
                if (sandboxApp is not null) { await sandboxApp.DisposeAsync(); }
                ports.Dispose();
                TempDirectory.DeleteIfPresent(shortRootDir);
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                OwnerHttpClient.Dispose();
                EdgeHttpClient.Dispose();
                try { await _kernelApp.StopAsync(); }
                finally { await _kernelApp.DisposeAsync(); }
                try { await _sandboxApp.StopAsync(); }
                finally { await _sandboxApp.DisposeAsync(); }
            }
            finally
            {
                _ports.Dispose();
                TempDirectory.DeleteIfPresent(_shortRootDir);
            }
        }

        private static async Task<WebApplication> StartUnixSandboxWorkerAsync(
            string workerSocketPath,
            string edgeSocketPath,
            string enrollKey,
            CancellationToken ct)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Development",
                ApplicationName = typeof(UnixSocketEdgeFacts).Assembly.GetName().Name,
                ContentRootPath = Path.GetTempPath(),
            });
            builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
            builder.WebHost.UseUrls();
            builder.WebHost.ConfigureKestrel(kestrel =>
            {
                kestrel.ListenUnixSocket(workerSocketPath, listen => listen.Protocols = HttpProtocols.Http1AndHttp2);
            });

            builder.Services.AddHttpClient("SandboxKernel", static client => client.BaseAddress = new Uri("http://localhost", UriKind.Absolute))
                .ConfigurePrimaryHttpMessageHandler(() => UnixSocketReadinessProbe.CreateUnixSocketsHttpHandler(edgeSocketPath));
            builder.Services.AddSingleton(sp => new AppSandboxHost(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient("SandboxKernel"),
                new Uri("http://localhost", UriKind.Absolute),
                sp.GetRequiredService<ILogger<AppSandboxHost>>()));

            var app = builder.Build();
            app.MapGet("/health", (AppSandboxHost host) => Results.Ok(new { status = "ok", loadedApps = host.LoadedAppCount }));

            var enrollKeyBytes = Encoding.UTF8.GetBytes(enrollKey);
            var apps = app.MapGroup("/apps");
            apps.AddEndpointFilter(async (context, next) =>
            {
                if (!context.HttpContext.Request.Headers.TryGetValue("X-Sandbox-Enroll-Key", out var provided)
                    || provided.Count != 1)
                {
                    return Results.Unauthorized();
                }

                var providedBytes = Encoding.UTF8.GetBytes(provided[0] ?? string.Empty);
                if (providedBytes.Length != enrollKeyBytes.Length
                    || !CryptographicOperations.FixedTimeEquals(providedBytes, enrollKeyBytes))
                {
                    return Results.Unauthorized();
                }

                return await next(context).ConfigureAwait(false);
            });

            apps.MapPost("/deploy", async (DeployAppRequest req, AppSandboxHost host, CancellationToken reqCt)
                => Results.Ok(await host.DeployAsync(req, reqCt).ConfigureAwait(false)));
            apps.MapPost("/dispatch", async (DispatchAppRequest req, AppSandboxHost host, CancellationToken reqCt) =>
            {
                try
                {
                    return Results.Ok(await host.DispatchAsync(req, reqCt).ConfigureAwait(false));
                }
                catch (KeyNotFoundException ex)
                {
                    return Results.NotFound(new { error = ex.Message });
                }
            });
            apps.MapPost("/unload", async (UnloadAppRequest req, AppSandboxHost host, CancellationToken reqCt)
                => Results.Ok(await host.UnloadAsync(req.BrainId, req.AppKey, reqCt).ConfigureAwait(false)));

            await app.StartAsync(ct);
            return app;
        }
    }
}
