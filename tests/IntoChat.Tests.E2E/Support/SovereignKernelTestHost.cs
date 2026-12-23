using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using IntoChat.Access;
using IntoChat.Capabilities.Http;
using IntoChat.Capabilities.Mesh;
using IntoChat.Contracts;
using IntoChat.Contracts.Decisions;
using IntoChat.Graph;
using IntoChat.Modules.Configuration;
using IntoChat.Neurons;
using IntoChat.Host.Mesh;
using IntoChat.Testing;
using IntoChat.Aspire;
using IntoChat.Aspire.Screens;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.Apps.Skills;
using IntoChat.Boot.Contracts;
using IntoChat.Host.Configuration;
using IntoChat.Host.Custody.Ephemeral;
using IntoChat.Host.Custody.PinVault;
using IntoChat.Host.Strategies;
using IntoChat.Kernel;
using IntoChat.Runtime.Hosting;
using IntoChat.Modules.AI.Decisions;
using IntoChat.Modules.AI.Inference;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Perception;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.AI.Resonance.Application;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Apps.DevBox;
using IntoChat.Modules.Apps.Installations;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Modules.Behaviors;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Support;

internal sealed class SovereignKernelTestHost : IAsyncDisposable
{
    public const string DefaultLocalChatModelId = "qwen2.5-coder-14b-uncensored";
    public const string DefaultEmbedModelId = "embeddinggemma";

    private static readonly SemaphoreSlim AmnesicHostGate = new(1, 1);
    private readonly WebApplication _app;
    private readonly bool _holdsAmnesicGate;

    private SovereignKernelTestHost(WebApplication app, Uri baseUri, string? presenceToken, string ownerBrainId, bool holdsAmnesicGate)
    {
        _app = app;
        BaseUri = baseUri;
        PresenceToken = presenceToken;
        OwnerBrain = new BrainId(ownerBrainId);
        _holdsAmnesicGate = holdsAmnesicGate;
    }

    public Uri BaseUri { get; }
    public string? PresenceToken { get; }
    public IServiceProvider Services => _app.Services;
    public BrainId OwnerBrain { get; }

    public IDisposable EnterOwner(string? name = null, string? account = null)
        => EnterBrainOwner(name ?? AccountSession.DefaultLogin, account ?? AccountSession.DefaultLogin, OwnerBrain);

    public IDisposable EnterBrainOwner(string name, string account, BrainId brainId)
    {
        var edge = Services.GetRequiredService<CallerAuthority>();
        return edge.Enter(edge.Person(name, account, brainId));
    }

    public TNeuron GetNeuron<TNeuron>(BrainId brainId, string key) where TNeuron : class
    {
        var proxies = Services.GetRequiredService<INeuronProxies>();
        var neuronType = PlainNeuronContracts.TypeOf(typeof(TNeuron))
            ?? throw new InvalidOperationException($"Unknown neuron contract {typeof(TNeuron).Name}");
        return proxies.Get<TNeuron>(new NeuronId(brainId, neuronType, key));
    }

    public TNeuron GetOwnerNeuron<TNeuron>(BrainId brainId, string key, string? accountName = null) where TNeuron : class
    {
        var edge = Services.GetRequiredService<CallerAuthority>();
        using var _ = edge.Enter(edge.Person(accountName ?? AccountSession.DefaultLogin, "Owner", brainId));
        return GetNeuron<TNeuron>(brainId, key);
    }

    public Task<McpClient> CreateLoopbackMcpClientAsync(CancellationToken ct)
    {
        var token = PresenceToken ?? throw new InvalidOperationException("No presence token available for loopback MCP client.");
        var http = new HttpClient { BaseAddress = BaseUri, Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.TryAddWithoutValidation(PresenceProof.HeaderName, token);
        return McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri(BaseUri, "/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                },
                http,
                ownsHttpClient: true),
            cancellationToken: ct);
    }

    public static async Task<T> CallMcpJsonAsync<T>(
        McpClient client,
        string toolName,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken ct)
    {
        var result = await client.CallToolAsync(toolName, arguments, cancellationToken: ct).ConfigureAwait(false);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{toolName}' failed: {text}");
        Assert.False(string.IsNullOrWhiteSpace(text), $"MCP tool '{toolName}' returned empty response.");
        return JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException($"Failed to deserialize '{toolName}' response: {text}");
    }

    public static async Task<SovereignKernelTestHost> StartAsync(
        string homePath,
        string? presenceFileOverride = null,
        string? ownerBrainId = null,
        bool useInProcessRoslyn = false,
        Action<IServiceCollection>? configureServices = null,
        IReadOnlyDictionary<string, string?>? extraConfig = null,
        CancellationToken ct = default)
    {
        var isAmnesic = SovereignHome.IsAmnesicToken(homePath);
        if (isAmnesic)
        {
            await AmnesicHostGate.WaitAsync(ct).ConfigureAwait(false);
        }

        try
        {
    
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Development",
                ApplicationName = typeof(KernelHost).Assembly.FullName,
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            var userIntoChatRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".intochat");
            var devicesSection = ModuleConfiguration.ModuleOptionsSection("devices");
            var configMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                [IntoChatOSNames.HomeKey] = homePath,
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal,
                [IntoChatOSNames.LocalModelKey] = DefaultLocalChatModelId,
                ["IntoChatOS:Edge:TrustLoopbackAgents"] = "false",
                ["OrleansDashboard:Enabled"] = "false",
                ["IntoChatOS:OrleansDashboard:Enabled"] = "false",
                [$"{devicesSection}:Ollama:Enabled"] = "true",
                [$"{devicesSection}:Ollama:Endpoint"] = IntoChatOSNames.LocalOllamaEndpoint,
                [$"{devicesSection}:LlamaCpp:Enabled"] = "true",
                [$"{devicesSection}:LlamaCpp:ModelDirectory"] = Path.Combine(userIntoChatRoot, "models", "llama-cpp"),
                [$"{devicesSection}:LlamaCpp:BinaryDirectory"] = Path.Combine(userIntoChatRoot, "runtimes", "llama-cpp"),
                [$"{devicesSection}:FoundryLocal:Enabled"] = "false",
                [$"{devicesSection}:SherpaOnnx:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("sandbox")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("roslyn")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("artcraft")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("playwright")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("postgres")}:Enabled"] = "false",
            };
            if (!string.IsNullOrWhiteSpace(presenceFileOverride))
            {
                configMap[PresenceProof.TokenFileConfigurationKey] = presenceFileOverride;
            }

            if (extraConfig is not null)
            {
                foreach (var kv in extraConfig)
                {
                    configMap[kv.Key] = kv.Value;
                }
            }

            builder.Configuration.AddInMemoryCollection(configMap);
            builder.AddIntoChatOSKernel();

            if (useInProcessRoslyn)
            {
                InProcessRoslynSandboxSupport.Install(builder.Services);
            }

            configureServices?.Invoke(builder.Services);
            var app = builder.Build();
            app.MapIntoChatOSKernel();
            try
            {
                await app.StartAsync(ct).ConfigureAwait(false);

                string? token = null;
                if (!isAmnesic)
                {
                    var presencePath = Path.Combine(homePath, "run", "presence");
                    token = await TestHome.ReadPresenceTokenAsync(presencePath, ct, TimeSpan.FromSeconds(15)).ConfigureAwait(false);
                }

                var address = app.Services.GetRequiredService<IServer>()
                    .Features.Get<IServerAddressesFeature>()!
                    .Addresses
                    .First();

                return new SovereignKernelTestHost(app, new Uri(address), token, ownerBrainId ?? AccountSession.DefaultLogin, isAmnesic);
            }
            catch
            {
                await app.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        catch
        {
            if (isAmnesic)
            {
                AmnesicHostGate.Release();
            }

            throw;
        }
    }

    public async Task<(IModelRoleClient Chat, int GemmaRawDim, int AlignedDim)> VerifyLiveQwen14BAndEmbeddingGemmaAsync(
        BrainId brain,
        CancellationToken ct,
        bool verifyHybridCompasses = false)
    {
        var roleClients = Services.GetRequiredService<IModelRoleClients>();
        var decision = await roleClients.DecideAsync(brain, ModelRole.Chat, ct).ConfigureAwait(false);
        Assert.NotNull(decision);
        Assert.Equal(DefaultLocalChatModelId, decision!.Model);

        var chatClient = await roleClients.ResolveAsync(brain, ModelRole.Chat, ct: ct).ConfigureAwait(false);
        Assert.Equal(DefaultLocalChatModelId, chatClient.Model.Model);
        var warmup = await chatClient.GenerateAsync(
            new InferenceRequest([new AiMessage("user", [new AiText("Reply with ONLY the word READY.")])]),
            ct).ConfigureAwait(false);
        var warmupText = string.Concat(warmup.Messages.SelectMany(static m => m.Content.OfType<AiText>()).Select(static t => t.Text));
        Assert.False(string.IsNullOrWhiteSpace(warmupText), "Live Local Qwen 14B returned empty warmup response.");
        WriteMetric($"[Qwen 14B Live] Provider={chatClient.Model.Provider} Model={chatClient.Model.Model} Reply='{warmupText.Trim()}' Tokens={warmup.Usage?.TotalTokens}");

        var ollama = Services.GetServices<ILocalRuntime>().FirstOrDefault(static r => r.Id == RuntimeId.Ollama);
        Assert.NotNull(ollama);
        var gemmaEmbedder = ollama!.Embed(KnownModels.EmbeddingGemma.Id);
        Assert.NotNull(gemmaEmbedder);
        var rawGemma = await gemmaEmbedder!.GenerateAsync(["Codebase Guardian DDD Orleans DB0050 PublishAot"], cancellationToken: ct).ConfigureAwait(false);
        Assert.Single(rawGemma);
        Assert.Equal(768, rawGemma[0].Vector.Length);

        var embedder = Services.GetRequiredService<IMemoryEmbedder>();
        var compass = await embedder.EmbedAsync("Codebase Guardian DDD Orleans DB0050 PublishAot", ct).ConfigureAwait(false);
        Assert.Equal(HybridMemoryEmbedder.LocalDimension, compass.Length);
        if (verifyHybridCompasses)
        {
            Assert.Contains(compass, static v => Math.Abs(v) > 1e-6f);
            var parallelCompasses = await embedder.EmbedParallelCompassesAsync("MS Learn preflight verification for .NET 11 DDD grain architecture", ct).ConfigureAwait(false);
            WriteMetric($"[Ollama {DefaultEmbedModelId} Live] RawDim={rawGemma[0].Vector.Length}, AlignedDim={compass.Length}, Compasses=[{string.Join(", ", parallelCompasses.Select(c => $"{c.ModelId}:{c.Vector.Length}"))}]");
        }

        return (chatClient, rawGemma[0].Vector.Length, compass.Length);
    }

    public static void WriteMetric(string line)
    {
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        Console.WriteLine(line);
    }

    public static int ReserveLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public static string? FindBuiltAotKernelExecutable(string repoRoot)
    {
        var candidates = new[]
        {
            Path.Combine(repoRoot, "artifacts", "publish", "IntoChat.Kernel", "release_win-x64", "IntoChat.Kernel.exe"),
            Path.Combine(repoRoot, "artifacts", "publish", "IntoChat.Kernel", "release_linux-x64", "IntoChat.Kernel"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static async Task<(int ExitCode, byte[] StdoutBytes, string Stderr)> RunCustodyCliAsync(
        string executablePath,
        string[] args,
        byte[] stdinBytes,
        string masterKeyBase64,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment[IntoChatOSNames.MasterKeyEnvironmentVariable] = masterKeyBase64;
        psi.Environment["SPIKE_WINDOWS"] = "0";

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {executablePath}");
        await proc.StandardInput.BaseStream.WriteAsync(stdinBytes, ct).ConfigureAwait(false);
        await proc.StandardInput.BaseStream.FlushAsync(ct).ConfigureAwait(false);
        proc.StandardInput.Close();

        using var ms = new MemoryStream();
        var stdoutTask = proc.StandardOutput.BaseStream.CopyToAsync(ms, ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        await stdoutTask.ConfigureAwait(false);
        return (proc.ExitCode, ms.ToArray(), await stderrTask.ConfigureAwait(false));
    }

    public static async Task<SkillBundle> ExchangeBundleOverMesh7443Async(
        SkillBundle bundle,
        byte[] bundleBytes,
        CancellationToken ct)
    {
        var brainA = new BrainId("m10-peer-a");
        var brainB = new BrainId("m10-peer-b");
        var ownerPortA = ReserveLoopbackPort();
        var meshPortA = ReserveLoopbackPort();
        var ownerPortB = ReserveLoopbackPort();
        var meshPortB = ReserveLoopbackPort();

        var now = DateTimeOffset.UtcNow;
        using var keyA = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var keyB = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var peerACert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(keyA, brainA.Value, now, TimeSpan.FromDays(1), [IPAddress.Loopback]);
        using var peerBCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(keyB, brainB.Value, now, TimeSpan.FromDays(1), [IPAddress.Loopback]);
        var peerASpkiBytes = keyA.ExportSubjectPublicKeyInfo();
        var peerBSpkiBytes = keyB.ExportSubjectPublicKeyInfo();
        var peerASpki = Convert.ToBase64String(peerASpkiBytes);
        var peerBSpki = Convert.ToBase64String(peerBSpkiBytes);

        using var trustA = new DynamicMeshTrustStore();
        using var trustB = new DynamicMeshTrustStore();
        trustA.SetExplicitLocalNodeIdentity(keyA, peerACert);
        trustB.SetExplicitLocalNodeIdentity(keyB, peerBCert);

        var peerBTargetOnA = new MeshPeerTarget(brainB.Value, $"https://127.0.0.1:{meshPortB}", peerBSpki, [MeshScopes.ShardRead, MeshScopes.ShardReadWrite], 64L * 1024 * 1024, 120);
        var peerATargetOnB = new MeshPeerTarget(brainA.Value, $"https://127.0.0.1:{meshPortA}", peerASpki, [MeshScopes.ShardRead, MeshScopes.ShardReadWrite], 64L * 1024 * 1024, 120);
        trustA.ApplySnapshot(brainA, peerASpkiBytes, new MeshStatusSnapshot(0, [peerBTargetOnA], 0));
        trustB.ApplySnapshot(brainB, peerBSpkiBytes, new MeshStatusSnapshot(0, [peerATargetOnB], 0));

        var shardDirA = Path.Combine(Path.GetTempPath(), $"ic-m10-mesh-a-{Guid.NewGuid():N}");
        var shardDirB = Path.Combine(Path.GetTempPath(), $"ic-m10-mesh-b-{Guid.NewGuid():N}");
        Directory.CreateDirectory(shardDirA);
        Directory.CreateDirectory(shardDirB);

        try
        {
            using var shardStoreA = new FileSystemMeshShardStore(shardDirA, hostMaxBytesPerOwner: 64L * 1024 * 1024);
            using var shardStoreB = new FileSystemMeshShardStore(shardDirB, hostMaxBytesPerOwner: 64L * 1024 * 1024);
            await using var hostA = BuildMeshSkillWebHost(ownerPortA, meshPortA, peerACert, trustA, shardStoreA);
            await using var hostB = BuildMeshSkillWebHost(ownerPortB, meshPortB, peerBCert, trustB, shardStoreB);
            await hostA.StartAsync(ct).ConfigureAwait(false);
            await hostB.StartAsync(ct).ConfigureAwait(false);

            try
            {
                var egressA = Egress.StandaloneMeshPeer(new MeshPeerOptions(peerACert, new PinnedPeerCertificateValidator(trustA.IsTrustedPeerSpki).Validate, AllowLoopbackDirect: true, Tls13Only: true));
                var egressB = Egress.StandaloneMeshPeer(new MeshPeerOptions(peerBCert, new PinnedPeerCertificateValidator(trustB.IsTrustedPeerSpki).Validate, AllowLoopbackDirect: true, Tls13Only: true));

                var spA = new ServiceCollection().AddSingleton(trustA).AddSingleton(egressA).AddSingleton(TimeProvider.System).BuildServiceProvider();
                var spB = new ServiceCollection().AddSingleton(trustB).AddSingleton(egressB).AddSingleton(TimeProvider.System).BuildServiceProvider();

                await using var osA = TestHost.Local(o => { o.DefaultBrain = brainA; o.Services = spA; });
                await using var osB = TestHost.Local(o => { o.DefaultBrain = brainB; o.Services = spB; });
                osA.Register<MeshNeuron>();
                osB.Register<MeshNeuron>();

                var wireCasHash = Convert.ToHexStringLower(SHA256.HashData(bundleBytes));
                var card = new MeshSharedSkillCard(
                    SkillId: bundle.Manifest.SkillId,
                    Publisher: bundle.Manifest.Publisher,
                    Title: bundle.Manifest.Title,
                    Summary: bundle.Manifest.Summary,
                    Version: bundle.Manifest.Version,
                    Icon: bundle.Manifest.Icon,
                    CompiledHeadCount: bundle.Manifest.CompiledHeadCount,
                    ZettelCount: bundle.Manifest.ZettelCount,
                    RuleCount: bundle.Manifest.RuleCount,
                    HeldOutPassAt1: bundle.EvalCertificate.HeldOutPassAt1,
                    ExpectedCalibrationError: bundle.EvalCertificate.ExpectedCalibrationError,
                    BundleSizeBytes: bundleBytes.LongLength,
                    RequiredEntityContracts: bundle.Manifest.RequiredEntityContracts,
                    Sha256: bundle.Sha256,
                    BundleCasHash: wireCasHash,
                    BundleJsonBase64: Convert.ToBase64String(bundleBytes),
                    SourcePeerId: brainA.Value,
                    SharedAtUtc: now);

                using (osA.Edge.Enter(TestCallers.Stand(osA.Edge.Person("alice", "acct-alice", brainA), Standing.Owner)))
                {
                    var meshA = osA.Get<IMesh>(new NeuronId(brainA, MeshModule.ManifestName, IMesh.DefaultKey));
                    await meshA.RegisterPeer(peerBTargetOnA);
                    var shareReceipt = await meshA.ShareSkillToPeer(brainB.Value, card);
                    Assert.True(shareReceipt.DeliveredDirect, shareReceipt.Note);
                }

                Assert.True(ShardCid.TryParse(wireCasHash, out var shardCid));
                await shardStoreA.PutShardAsync(brainB.Value, shardCid, bundleBytes, 32L * 1024 * 1024, ct).ConfigureAwait(false);

                using (osB.Edge.Enter(TestCallers.Stand(osB.Edge.Person("bob", "acct-bob", brainB), Standing.Owner)))
                {
                    var meshB = osB.Get<IMesh>(new NeuronId(brainB, MeshModule.ManifestName, IMesh.DefaultKey));
                    await meshB.RegisterPeer(peerATargetOnB);
                    var receiveReceipt = await meshB.ReceiveSharedSkill(card with { BundleJsonBase64 = null });
                    Assert.True(receiveReceipt.DeliveredDirect, receiveReceipt.Note);
                    var stored = Assert.Single(await meshB.ListSharedSkills());
                    var decoded = JsonSerializer.Deserialize(Convert.FromBase64String(stored.BundleJsonBase64!), MarketplaceContractsJson.Default.SkillBundle);
                    Assert.NotNull(decoded);
                    return decoded!;
                }
            }
            finally
            {
                await hostA.StopAsync(CancellationToken.None).ConfigureAwait(false);
                await hostB.StopAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            TempDirectory.DeleteIfPresent(shardDirA);
            TempDirectory.DeleteIfPresent(shardDirB);
        }
    }

    private static WebApplication BuildMeshSkillWebHost(
        int ownerPort,
        int meshPort,
        X509Certificate2 cert,
        DynamicMeshTrustStore trust,
        FileSystemMeshShardStore shardStore)
    {
        var certValidator = new PinnedPeerCertificateValidator(trust.IsTrustedPeerSpki);
        var grantVerifier = new CapabilityGrantVerifier(TimeProvider.System, trust.IsTrustedGrantIssuer, trust.GetMinimumRevocationEpoch);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.ConfigureIsolatedMeshEndpoints(ownerPort, meshPort, cert, certValidator, IPAddress.Loopback, tls13Only: true));
        builder.Services.AddSingleton<IMeshShardStore>(shardStore);
        builder.Services.AddSingleton(grantVerifier);
        var app = builder.Build();
        app.UseMeshPortIsolation(meshPort);
        app.MapBrainMesh(maxShardBytes: SkillBundle.MaxBundleBytes);
        MeshSkillEndpoints.Map(app, TimeProvider.System, SkillBundle.MaxBundleBytes);
        return app;
    }

    public static async Task<string> RenderObservatoryWithPinVaultAsync(
        PinVaultStatusReader pinReader,
        CancellationToken ct)
    {
        var resonance = new BrainResonanceCoordinator();
        var brainId = new BrainId("m10-obs-owner");
        await resonance.ObserveKnotAsync(
            brainId,
            new KnotObservation(
                PrimaryKnotId: "m10:sovereign-ready",
                Modality: KnotModality.Text,
                ContentCasSha256: null,
                EnvironmentAnchor: "m10",
                TiedKnotIds: ["topic:sovereign"],
                OutcomeScore: 1.0f,
                Summary: "M10 sovereign daily-driver readiness"),
            ct).ConfigureAwait(false);

        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AspireAppState.ConfiguredUrlKey] = "http://localhost:18888",
                ["IntoChatOS:Kernel:ReplicaId"] = "os-a",
                ["IntoChatOS:Kernel:ReplicaStatus"] = "os-a:Healthy,os-b:Standby",
            })
            .Build();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(cfg)
            .AddSingleton(pinReader)
            .AddSingleton(resonance)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestHost.Local(o =>
        {
            o.DefaultBrain = brainId;
            o.Services = services;
        });
        os.Register<ObservatoryTestAspireNeuron>();
        os.Register<AspireApp>();

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", brainId));
        await using var session = await AppSession.OpenAsync<AspireApp>(os, brain: brainId, ct: ct).ConfigureAwait(false);
        await session.Send(new AspireRefreshObservatory(), ct).ConfigureAwait(false);
        await os.Idle().ConfigureAwait(false);
        return (await session.Refresh(ct).ConfigureAwait(false)).View.GetRawText();
    }

    [Neuron("aspire")]
    private sealed class ObservatoryTestAspireNeuron : Neuron, IAspire
    {
        public Task<AspireResources> Resources() => Task.FromResult(new AspireResources(
            Connected: true,
            Items:
            [
                new AspireResource("os-a", "Container", null, [new AspireInstanceView("os-a-0", "Running", "Healthy", [], DateTimeOffset.UtcNow, null, [])]),
                new AspireResource("os-b", "Container", null, [new AspireInstanceView("os-b-0", "Running", "Standby", [], DateTimeOffset.UtcNow, null, [])]),
            ]));

        public Task<string[]> ConsoleLog(string resource, int tail = 50) => Task.FromResult<string[]>([]);
        public Task<AspireCommandResult> Execute(string resource, string command) => Task.FromResult(new AspireCommandResult(resource, command, true, "ok"));
        public Task RecordLogAsync(AspireLogEntry entry) => Task.CompletedTask;
        public Task RecordTraceAsync(AspireTraceSpan span) => Task.CompletedTask;
    }

    public static async Task<(IDisposable Scope, PinnedSecretReceiverVault Vault, PinVaultStatusReader Reader)> UnlockAndVerifyPinVaultStageAsync(
        string repoRoot,
        string testForgeSecret,
        CancellationToken ct)
    {
        var vaultScope = PinVaultZeroizationRegistry.EnterIsolatedTestScope();
        var pinVault = new PinnedSecretReceiverVault();
        try
        {
            using var ramCustody = new EphemeralRamMasterKeyCustody();
            var custodyWrapper = new CustodyEnvelopeWrapper(ramCustody);
            var secretBytes = Encoding.UTF8.GetBytes(testForgeSecret);
            var wrappedEnvelope = custodyWrapper.Wrap(secretBytes);
            var tamperedEnvelope = (byte[])wrappedEnvelope.Clone();
            tamperedEnvelope[^1] ^= 0xFF;
            Assert.ThrowsAny<CryptographicException>(() => custodyWrapper.Unwrap(tamperedEnvelope));
            Assert.Equal(secretBytes, custodyWrapper.Unwrap(wrappedEnvelope));

            var aotKernelExe = FindBuiltAotKernelExecutable(repoRoot);
            if (aotKernelExe is not null)
            {
                var keyA = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                var keyB = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                var wrapCli = await RunCustodyCliAsync(aotKernelExe, ["--custody-wrap", "wrap"], secretBytes, keyA, ct).ConfigureAwait(false);
                Assert.True(wrapCli.ExitCode == 0, $"AOT --custody-wrap wrap failed (exit={wrapCli.ExitCode}): {wrapCli.Stderr}");
                var wrongKeyCli = await RunCustodyCliAsync(aotKernelExe, ["--custody-wrap", "unwrap"], wrapCli.StdoutBytes, keyB, ct).ConfigureAwait(false);
                Assert.True(wrongKeyCli.ExitCode != 0 && wrongKeyCli.StdoutBytes.Length == 0);
                var validUnwrapCli = await RunCustodyCliAsync(aotKernelExe, ["--custody-wrap", "unwrap"], wrapCli.StdoutBytes, keyA, ct).ConfigureAwait(false);
                Assert.Equal(0, validUnwrapCli.ExitCode);
                Assert.Equal(secretBytes, validUnwrapCli.StdoutBytes);
            }

            pinVault.StoreSecret("github-pat", secretBytes);
            var pinReader = new PinVaultStatusReader(pinVault, statusJsonReader: _ => Task.FromResult<string?>("""{"version":1,"entries":[{"name":"github-pat","receiver_present":true}]}"""));
            var pinSnapshot = await pinReader.ReadAsync(ct, forceRefresh: true).ConfigureAwait(false);
            var pinEntry = Assert.Single(pinSnapshot.Entries);
            Assert.True(pinEntry.Name == "github-pat" && pinEntry.UnlockedInRam);
            Assert.DoesNotContain(testForgeSecret, JsonSerializer.Serialize(pinSnapshot, JsonSerializerOptions.Web), StringComparison.Ordinal);
            WriteMetric($"[Stage 2 PinVault] Unlocked=github-pat AotCliChecked={aotKernelExe is not null} ZeroSecretInStatusJson=true");
            return (vaultScope, pinVault, pinReader);
        }
        catch
        {
            pinVault.Dispose();
            vaultScope.Dispose();
            throw;
        }
    }

    public static async Task VerifyMcpSurfaceHasZeroSecretLeaksAsync(McpClient mcp, string forbiddenSecret, CancellationToken ct)
    {
        var tools = await mcp.ListToolsAsync(cancellationToken: ct).ConfigureAwait(false);
        Assert.Contains(tools, static t => t.Name == "neurons_list");

        var transcripts = new List<string>();
        foreach (var tool in tools)
        {
            transcripts.Add($"{tool.Name}\n{tool.Description}");
            Assert.DoesNotContain("pin-vault", tool.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("unwrap", tool.Name, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var (toolName, args) in new (string, Dictionary<string, object?>)[]
        {
            ("neurons_list", []),
            ("codebase_search", new() { ["query"] = "PIN_VAULT_WRAP" }),
            ("codebase_search", new() { ["query"] = "--unwrap" }),
        })
        {
            var callRes = await mcp.CallToolAsync(toolName, args, cancellationToken: ct).ConfigureAwait(false);
            transcripts.Add(string.Join('\n', callRes.Content.OfType<TextContentBlock>().Select(static b => b.Text)));
        }

        Assert.DoesNotContain(forbiddenSecret, string.Join('\n', transcripts), StringComparison.Ordinal);
        Assert.All(Environment.GetEnvironmentVariables().Values.Cast<object?>(), v => Assert.DoesNotContain(forbiddenSecret, v?.ToString() ?? string.Empty, StringComparison.Ordinal));
    }

    public static async Task<SkillBundle> ExportVerifyAndExchangeGuardianSkillAsync(
        SovereignKernelTestHost hostA,
        string exportDir,
        CancellationToken ct)
    {
        Directory.CreateDirectory(exportDir);
        var guardianBundlePath = Path.Combine(exportDir, "codebase-guardian.intochatskill");
        SkillPackResult packResult;
        using (hostA.EnterOwner())
        {
            var seedBundle = CodebaseGuardianSkill.Bundle;
            var masteryA = hostA.GetOwnerNeuron<ISkillMastery>(hostA.OwnerBrain, ISkillMastery.DefaultKey);
            var masterA = await masteryA.MasterAsync(seedBundle, seedBundle.Sha256, ct);
            Assert.True(masterA.Succeeded, masterA.Error);

            var skillA = hostA.GetOwnerNeuron<ISkill>(hostA.OwnerBrain, IScriptCursor.Name(CapabilityRef.Parse(seedBundle.Manifest.SkillId).Slug));
            var primaryScript = seedBundle.Scripts.FirstOrDefault();
            var primaryFeature = seedBundle.FeatureFiles.FirstOrDefault();
            _ = await skillA.SyncInstalled(
                new SkillInstalledSeed(
                    Title: seedBundle.Manifest.Title,
                    Summary: seedBundle.Manifest.Summary,
                    CSharpSource: primaryScript?.Source ?? string.Empty,
                    FeatureText: primaryFeature?.Content ?? string.Empty,
                    Sha256: primaryScript?.Sha256 ?? string.Empty,
                    ConsentedContracts: seedBundle.Manifest.RequiredEntityContracts ?? []),
                ct);

            var packagerA = hostA.GetOwnerNeuron<ISkillPackager>(hostA.OwnerBrain, ISkillPackager.DefaultKey);
            packResult = await packagerA.PackAsync(seedBundle.Manifest.SkillId, "1.0.0", guardianBundlePath, ct);
        }

        Assert.True(packResult.Succeeded && packResult.Bundle is not null && packResult.SafetyScan is { Passed: true }, packResult.Error);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(packResult.Bundle!, out var sigErr), sigErr);
        var bundleBytes = await File.ReadAllBytesAsync(guardianBundlePath, ct).ConfigureAwait(false);
        Assert.InRange(bundleBytes.LongLength, 1, SkillBundle.MaxBundleBytes);

        var cliOut = new StringWriter();
        var cliErr = new StringWriter();
        var cliExit = await SkillCliBootstrap.RunAsync(["verify", guardianBundlePath], cliOut, cliErr, ct: ct).ConfigureAwait(false);
        Assert.True(cliExit == 0, $"intochat skill verify failed: {cliErr}");

        var transferredBundle = await ExchangeBundleOverMesh7443Async(packResult.Bundle!, bundleBytes, ct).ConfigureAwait(false);
        Assert.Equal(packResult.Bundle!.Sha256, transferredBundle.Sha256);
        return transferredBundle;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _app.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            if (_holdsAmnesicGate)
            {
                AmnesicHostGate.Release();
            }
        }
    }
}

