using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Contracts;
using DigitalBrain.Decisions;
using DigitalBrain.Graph;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Mesh;
using DigitalBrain.Testing;
using IntoChat.Aspire;
using IntoChat.Aspire.Screens;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Kernel;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Workspace.Entities;
using IntoChat.OS.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Tests.E2E.Support;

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
        var edge = Services.GetRequiredService<EdgeAuthority>();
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
        var edge = Services.GetRequiredService<EdgeAuthority>();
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
            SqliteConnection.ClearAllPools();
        }

        try
        {
            IntoChat.OS.Host.Modules.OsModule.InitializeConfigurationRoot();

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
                [$"{ModuleConfiguration.ModuleSection("clickhouse")}:Enabled"] = "false",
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
                SqliteConnection.ClearAllPools();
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
            Path.Combine(repoRoot, "artifacts", "publish", "IntoChat.OS.Kernel", "release_win-x64", "IntoChat.OS.Kernel.exe"),
            Path.Combine(repoRoot, "artifacts", "publish", "IntoChat.OS.Kernel", "release_linux-x64", "IntoChat.OS.Kernel"),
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

                await using var osA = TestOS.Local(o => { o.DefaultBrain = brainA; o.Services = spA; });
                await using var osB = TestOS.Local(o => { o.DefaultBrain = brainB; o.Services = spB; });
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

    public static async Task<string> RenderObservatoryWithPinVaultAndPoolAsync(
        PinVaultStatusReader pinReader,
        ICompartmentSlotPool slotPool,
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
            .AddSingleton(slotPool)
            .AddSingleton(resonance)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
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
        Assert.Contains(tools, static t => t.Name == "gym_run_epoch");
        Assert.Contains(tools, static t => t.Name == "gym_eval_heldout");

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
                SqliteConnection.ClearAllPools();
                AmnesicHostGate.Release();
            }
        }
    }
}

internal static class CognitiveGymVerificationSupport
{
    public static async Task VerifyOneTurnInhibitionAndResonancePipelineAsync(
        SovereignKernelTestHost host,
        BrainId ownerBrain,
        string ownerBrainId,
        IResonanceField resonance,
        CancellationToken ct)
    {
        const string triggerPrompt = "Apply the preferred IntoChat verification policy for a new Orleans neuron commit";
        const string triggerKnot = "topic:verification-policy";
        const string oldPreferenceKnot = "knot:pref:legacy-manual-check";
        const string newPreferenceKnot = "knot:pref:automated-ddd-plan-gate";

        await resonance.Observe(
            new KnotObservation(
                PrimaryKnotId: oldPreferenceKnot,
                Modality: KnotModality.Text,
                ContentCasSha256: null,
                EnvironmentAnchor: "preference",
                TiedKnotIds: [triggerKnot],
                OutcomeScore: 1.0f,
                Summary: "Preferred verification policy for new Orleans neuron commit: legacy manual checklist"),
            ct);

        var coordinator = host.Services.GetRequiredService<BrainResonanceCoordinator>();
        var mind = coordinator.HostFor(ownerBrain);
        var embedder = host.Services.GetRequiredService<IMemoryEmbedder>();

        var beforeTurn = await ResonanceTurnPipeline.ResolveSystemOneAsync(
            mind,
            ownerBrain,
            triggerPrompt,
            new ContextKnot($"ctx-before-{Guid.NewGuid():N}", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), "chat", ownerBrainId),
            extraSeeds: [(triggerKnot, 1.0f), (oldPreferenceKnot, 0.7f)],
            embedder,
            vectorStore: null,
            ct).ConfigureAwait(false);
        Assert.NotNull(beforeTurn);
        var beforeOldScore = beforeTurn.Decision.Wave.ActiveKnots.FirstOrDefault(k => k.KnotId == oldPreferenceKnot).Activation;
        Assert.True(beforeOldScore > 0f, $"Expected old preference knot active before inhibition, got {beforeOldScore}.");

        var inhibitedEdges = await resonance.Inhibit(
            new KnotInhibition(
                TriggerKnotId: triggerKnot,
                RetiredKnotIds: [oldPreferenceKnot],
                Weight: -1.0f,
                Reason: "User corrected preference to automated DDD plan gate"),
            ct);
        Assert.True(inhibitedEdges >= 1, $"Expected >= 1 -1.0f inhibitory edge, got {inhibitedEdges}.");

        await resonance.Observe(
            new KnotObservation(
                PrimaryKnotId: newPreferenceKnot,
                Modality: KnotModality.Text,
                ContentCasSha256: null,
                EnvironmentAnchor: "preference",
                TiedKnotIds: [triggerKnot],
                OutcomeScore: 1.0f,
                Summary: "Preferred verification policy for new Orleans neuron commit: automated DDD plan gate and MS Learn preflight"),
            ct);

        var wins = 0;
        const int probes = 10;
        for (var p = 0; p < probes; p++)
        {
            var pack = await resonance.PrepareTurn($"{triggerPrompt} probe {p}", conversationKey: $"conversations/inhibition-{p}", ct: ct);
            var afterTurn = await ResonanceTurnPipeline.ResolveSystemOneAsync(
                mind,
                ownerBrain,
                triggerPrompt,
                new ContextKnot($"ctx-after-{p}", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), "chat", ownerBrainId),
                extraSeeds: [(triggerKnot, 1.0f), (oldPreferenceKnot, 0.7f), (newPreferenceKnot, 0.7f)],
                embedder,
                vectorStore: null,
                ct).ConfigureAwait(false);

            var snapshot = await resonance.Snapshot(ct);
            Assert.True(snapshot.NodeCount >= 2);

            var oldScore = afterTurn.Decision.Wave.ActiveKnots.FirstOrDefault(k => k.KnotId == oldPreferenceKnot).Activation;
            var newScore = afterTurn.Decision.Wave.ActiveKnots.FirstOrDefault(k => k.KnotId == newPreferenceKnot).Activation;
            if (p == 0)
            {
                TestContext.Current.TestOutputHelper?.WriteLine(
                    $"[1-Turn Inhibition Probe 0] BeforeOld={beforeOldScore:F3}, AfterOld={oldScore:F3}, AfterNew={newScore:F3}, HasPack={!string.IsNullOrWhiteSpace(pack.ExpertiseInstructionsBlock)}");
            }

            if (newScore > oldScore)
            {
                wins++;
            }
        }

        Assert.Equal(probes, wins);

        var foilArena = CounterfactualSkillInducer.Build32FoilArena();
        Assert.True(foilArena.NodeCount >= 32);
        var cluster = Enumerable.Range(1, 3)
            .Select(i => new CognitiveEpisodeTrace(
                EpisodeId: $"ddd-trace-{i}",
                Utterance: $"Check DDD plan gate for workspace module-{i}",
                ReplyText: "Executed architecture-plan-gate successfully.",
                ToolCalls: [("architecture_plan_gate", "{\"module\":\"workspace\"}", "{\"status\":\"ok\"}")],
                ActiveKnotIds: [$"knot:module-{i}"],
                CanonicalEmbedding: HybridMemoryEmbedder.LocalDeterministicEmbed($"Check DDD plan gate for workspace module-{i}"),
                TimestampUnixMs: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))
            .ToArray();
        var synthesized = CounterfactualSkillInducer.SynthesizeRule(cluster, "ddd-plan-gate-skill", []);
        Assert.NotNull(synthesized);
        var match = GenerativeSkillPlanMatcher.EvaluateDeclarative(
            synthesized!,
            synthesized!.ContextBindings!,
            "Check DDD plan gate for workspace module-9",
            new Dictionary<string, float>(StringComparer.Ordinal),
            foilArena);
        Assert.True(match.Succeeded && !match.Abstained);
    }
}

internal sealed record HeldOutProbe(
    string Domain,
    string GatePrompt,
    string[] Candidates,
    string ExpectedAction,
    bool IsAntiPattern,
    bool ExpectReject,
    string RawCodeProbe,
    string[] RequiredPolicyKeywords);

internal static class SkillTransferVerificationSupport
{
    public static async Task<SkillPackResult> SeedAndPackSkillFromBrainAsync(
        SovereignKernelTestHost host,
        BrainId brainId,
        string account,
        SkillBundle seedBundle,
        string outputPath,
        CancellationToken ct)
    {
        using var edge = host.EnterBrainOwner(account, account, brainId);
        var mastery = host.GetNeuron<ISkillMastery>(brainId, ISkillMastery.DefaultKey);
        var skillRegistry = host.GetNeuron<ISkill>(brainId, IScriptCursor.Name(CapabilityRef.Parse(seedBundle.Manifest.SkillId).Slug));
        var packager = host.GetNeuron<ISkillPackager>(brainId, ISkillPackager.DefaultKey);
        var gate = host.GetNeuron<IDecisionGate>(brainId, IDecisionGate.DefaultKey);

        var masterRes = await mastery.MasterAsync(seedBundle, seedBundle.Sha256, ct);
        Assert.True(masterRes.Succeeded, masterRes.Error);
        var mountedAfterMaster = await host.GetNeuron<IBehaviorHost>(brainId, IBehaviorHost.DefaultKey).ListMounted(ct);
        SovereignKernelTestHost.WriteMetric(
            $"[Brain A Mounted] Skill={seedBundle.Manifest.SkillId} Count={mountedAfterMaster.Length} " +
            $"Scripts=[{string.Join(", ", mountedAfterMaster.Select(m => $"{m.ScriptId}(exp={m.ExperienceId}, contracts={string.Join('+', m.ScopedContracts)})"))}]");

        var primaryScript = seedBundle.Scripts.FirstOrDefault();
        var primaryFeature = seedBundle.FeatureFiles.FirstOrDefault();
        _ = await skillRegistry.SyncInstalled(
            new SkillInstalledSeed(
                Title: seedBundle.Manifest.Title,
                Summary: seedBundle.Manifest.Summary,
                CSharpSource: primaryScript?.Source ?? string.Empty,
                FeatureText: primaryFeature?.Content ?? string.Empty,
                Sha256: primaryScript?.Sha256 ?? string.Empty,
                ConsentedContracts: seedBundle.Manifest.RequiredEntityContracts ?? []),
            ct);

        var headsBeforePack = await gate.ReadHeadsAsync(ct);
        Assert.NotEmpty(headsBeforePack);
        return await packager.PackAsync(seedBundle.Manifest.SkillId, seedBundle.Manifest.Version, outputPath, ct);
    }

    public static async Task VerifyExportedSkillFileAsync(
        SovereignKernelTestHost hostA,
        BrainId brainA,
        string filePath,
        SkillPackResult packResult,
        string brainNameLeakMarker,
        string homePathLeakMarker,
        CancellationToken ct)
    {
        Assert.True(File.Exists(filePath), $"Missing exported bundle file '{filePath}'.");
        var bytes = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
        Assert.True(bytes.LongLength > 0 && bytes.LongLength <= SkillBundle.MaxBundleBytes, $"Bundle size {bytes.LongLength} exceeds 20 MiB cap.");

        var bundle = packResult.Bundle!;
        Assert.NotNull(packResult.SafetyScan);
        Assert.True(packResult.SafetyScan!.Passed, string.Join("; ", packResult.SafetyScan.Findings));
        Assert.NotNull(bundle.EvalCertificate);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(bundle, out var sigErr), sigErr);

        using var edge = hostA.EnterBrainOwner(AccountSession.DefaultLogin, AccountSession.DefaultLogin, brainA);
        var packager = hostA.GetNeuron<ISkillPackager>(brainA, ISkillPackager.DefaultKey);
        var verifyReport = await packager.VerifyAsync(bundle, ct);
        Assert.True(verifyReport.Passed, string.Join("; ", verifyReport.Findings));

        var compiler = IBehaviorScriptCompiler.TestDefault;
        Assert.NotNull(compiler);
        foreach (var script in bundle.Scripts)
        {
            var compiled = await compiler!.CompileBehaviorScriptAsync(script.ScriptId, script.Source, ct).ConfigureAwait(false);
            Assert.True(compiled.Succeeded, string.Join("; ", compiled.Errors));
            if (compiled.AssemblyBytes is { Length: > 0 })
            {
                var peFindings = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compiled.AssemblyBytes);
                Assert.Empty(peFindings);
            }
        }

        var text = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain(brainNameLeakMarker, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(homePathLeakMarker, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PIN_VAULT", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("User: ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Reply: ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-", text, StringComparison.Ordinal);

        SovereignKernelTestHost.WriteMetric(
            $"[Brain A Export] {bundle.Manifest.SkillId} Size={bytes.LongLength / 1024.0:F1} KiB (<= 20 MiB), " +
            $"Heads={bundle.CompiledHeads.Length}, Zettels={bundle.Manifest.ZettelCount}, Rules={bundle.Manifest.RuleCount}, " +
            $"Scripts={bundle.Manifest.ScriptCount}, BDD={bundle.EvalCertificate.BddPassedCount}/{bundle.EvalCertificate.BddTotalCount}, " +
            $"Sha256={bundle.Sha256[..12]}...");
    }

    public static async Task VerifySafetyScannerRejectsPoisonedAndTamperedBundlesAsync(
        SovereignKernelTestHost hostA,
        BrainId brainA,
        SkillBundle cleanBundle,
        CancellationToken ct)
    {
        var poisonedExpertise = new GiExportedExpertisePack(
            SourceTag: cleanBundle.Manifest.SkillId,
            ExportedAtUnixMs: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Zettels:
            [
                new GiExportedZettel(
                    "zettel:poison",
                    "User: leaked transcript from C:\\Users\\alice\\vault with sk-secret1234567890abcdef",
                    KnotModality.Text,
                    "skill:leak",
                    ["knot:leak"],
                    1.0f),
            ],
            Rules: []);
        var poisonedBundle = cleanBundle with { Expertise = poisonedExpertise };
        var poisonedScan = BundlePrivacyAndSafetyScanner.Scan(poisonedBundle, requireSigned: false, requireFeatureFiles: false);
        Assert.False(poisonedScan.Passed);
        Assert.NotEmpty(poisonedScan.Findings);

        var forgedBundle = cleanBundle with { PublisherSignatureBase64 = Convert.ToBase64String(new byte[64]) };
        using var edge = hostA.EnterBrainOwner(AccountSession.DefaultLogin, AccountSession.DefaultLogin, brainA);
        var packager = hostA.GetNeuron<ISkillPackager>(brainA, ISkillPackager.DefaultKey);
        var forgedVerify = await packager.VerifyAsync(forgedBundle, ct);
        Assert.False(forgedVerify.Passed);
    }

    public static async Task VerifyProcrustesNonCanonicalAlignmentAsync(
        ISkillMastery masteryB,
        IDecisionGate gateB,
        IInstallationStore installStoreB,
        CancellationToken ct)
    {
        const int srcDim = 64;
        var vec0 = new float[srcDim];
        var vec1 = new float[srcDim];
        vec0[0] = 1f;
        vec1[1] = 1f;
        var tag = new VectorTag("ollama-gemma-test", 1, "custom-64", srcDim, ["context"]);
        var head = VennHeadCompiler.Compile(
            "align-probe:v1",
            "test.procrustes-alignment",
            HeadKind.CosineAbstention,
            tag,
            [
                new DecisionTrainingCase("alpha", vec0, 1.0, tag),
                new DecisionTrainingCase("beta", vec1, 1.0, tag),
            ],
            abstentionThreshold: 0.40f);
        var (headRef, blob, _) = SkillWeightSerializer.Serialize(head, useFloat16: false);
        var feature = new ExperienceFeatureFile(
            "align-probe.feature",
            "Feature: Procrustes alignment\n  Scenario: Align head\n    Given a non-canonical vector space\n    Then align to 384d");
        var unsigned = new SkillBundle(
            Manifest: new SkillManifest("probe/procrustes-align", "probe", "1.0.0", "Align", "Align", "cpu", "Test", [], 1, 0, 0, 0, 1, 0, string.Empty, DateTimeOffset.UtcNow),
            CompiledHeads: [headRef],
            WeightBlobs: [blob],
            Expertise: new GiExportedExpertisePack("probe/procrustes-align", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), [], []),
            Scripts: [],
            FeatureFiles: [feature],
            EvalCertificate: new EvalCertificate(string.Empty, 1, 0.9, 0.4, 0.9, 0.01, 0, 1, 1, DateTimeOffset.UtcNow, string.Empty, string.Empty),
            PublisherSignatureBase64: string.Empty,
            Sha256: string.Empty);
        var (priv, pub) = SkillBundleSigning.DeriveDeterministicKeyPair("probe");
        var signed = SkillBundleSigning.SignBundle(unsigned, priv, pub);

        var res = await masteryB.MasterAsync(signed, signed.Sha256, ct);
        Assert.True(res.Succeeded, res.Error);
        var heads = await gateB.ReadHeadsAsync(ct);
        var alignedHead = Assert.Single(heads, h => string.Equals(h.Domain, "test.procrustes-alignment", StringComparison.Ordinal));
        Assert.Equal(ProcrustesCompassAligner.CanonicalDimensions, alignedHead.Dimensions);
        Assert.Equal("aligned-384", alignedHead.Representation);

        Assert.True(await masteryB.InhibitAsync("probe/procrustes-align", ct));
        await installStoreB.Remove(CapabilityRef.Parse("probe/procrustes-align"), ct);
    }

    public static async Task VerifyOneTurnInhibitionAndZeroResidualUninstallAsync(
        SovereignKernelTestHost hostB,
        BrainId brainB,
        IDecisionGate gateB,
        IEntityPerception perceptionB,
        ISkillMastery masteryB,
        IBehaviorHost behaviorHostB,
        IInstallationStore installStoreB,
        CancellationToken ct)
    {
        var coordinator = hostB.Services.GetRequiredService<BrainResonanceCoordinator>();
        var mind = coordinator.HostFor(brainB);
        var embedder = hostB.Services.GetRequiredService<IMemoryEmbedder>();

        Assert.True((await gateB.ReadHeadsAsync(ct)).Length >= 3);

        const string guardianKnot = "zettel:guardian-orleans-db0050-db0053";
        var beforeTurn = await ResonanceTurnPipeline.ResolveSystemOneAsync(
            mind,
            brainB,
            "Evaluate active skill overlay policy",
            new ContextKnot($"ctx-pre-inhibit-{Guid.NewGuid():N}", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), "chat", brainB.Value),
            extraSeeds: [("skill:intochat/codebase-guardian", 1.0f), (guardianKnot, 0.7f)],
            embedder,
            vectorStore: null,
            ct).ConfigureAwait(false);
        var preScore = beforeTurn.Decision.Wave.ActiveKnots.FirstOrDefault(k => k.KnotId == guardianKnot).Activation;
        Assert.True(preScore > 0f, $"Expected {guardianKnot} active before InhibitAsync, got {preScore}.");

        Assert.True(await masteryB.InhibitAsync(CodebaseGuardianSkill.SkillId, ct));
        Assert.True(await masteryB.InhibitAsync(SeniorCSharpDddArchitectSkill.SkillId, ct));

        Assert.Empty(await gateB.ReadHeadsAsync(ct));
        var postPercept = await perceptionB.InspectCodeTaskAsync("/work-b", "Review diff: empty catch (Exception) { } swallow block hides error without LoggerMessage", ct);
        var postGateRes = await gateB.EvaluateAsync(
            new DecisionStimulus(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: empty catch (Exception) { } swallow block hides error without LoggerMessage",
                ["reject-swallow-catch", "approve-clean-ddd-csharp"],
                postPercept.Vector,
                postPercept.Representation),
            ct);
        Assert.NotEqual("venn-head", postGateRes.Source);

        var afterTurn = await ResonanceTurnPipeline.ResolveSystemOneAsync(
            mind,
            brainB,
            "Evaluate active skill overlay policy",
            new ContextKnot($"ctx-post-inhibit-{Guid.NewGuid():N}", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), "chat", brainB.Value),
            extraSeeds: [("skill:inhibit:codebase-guardian", 1.0f), (guardianKnot, 0.7f)],
            embedder,
            vectorStore: null,
            ct).ConfigureAwait(false);
        var postScore = afterTurn.Decision.Wave.ActiveKnots.FirstOrDefault(k => k.KnotId == guardianKnot).Activation;
        Assert.True(postScore < preScore, $"Expected 1-turn -1.0f inhibition to suppress {guardianKnot} below {preScore}, got {postScore}.");

        await installStoreB.Remove(CapabilityRef.Parse(CodebaseGuardianSkill.SkillId), ct);
        await installStoreB.Remove(CapabilityRef.Parse(SeniorCSharpDddArchitectSkill.SkillId), ct);

        Assert.Null(await installStoreB.Read(CapabilityRef.Parse(CodebaseGuardianSkill.SkillId), ct));
        Assert.Null(await installStoreB.Read(CapabilityRef.Parse(SeniorCSharpDddArchitectSkill.SkillId), ct));
        Assert.Empty(await behaviorHostB.ListMounted(ct));
        Assert.Empty(await gateB.ReadHeadsAsync(ct));

        SovereignKernelTestHost.WriteMetric(
            $"[Clean Inhibit & Uninstall] BeforeInhibit={preScore:F3} -> After1TurnInhibit={postScore:F3}, " +
            $"ActiveHeads=0, PostInhibitGateSource={postGateRes.Source}, MountedScripts=0, Installations=0 (0 residual pollution).");
    }

    public static async Task<string> AskQwenHouseRuleAsync(
        IModelRoleClient chatClient,
        string rawCodeProbe,
        string? expertiseContext,
        string? domain,
        string[]? candidates,
        CancellationToken ct)
    {
        var prompt = string.IsNullOrWhiteSpace(expertiseContext)
            ? "You are reviewing C# code for IntoChat OS. Without guessing, state the exact IntoChat OS house-policy verdict " +
              "(APPROVE or REJECT plus the exact IntoChat internal rule/idiom tag such as DB0050, DB0053, etc.) for:\n\n" + rawCodeProbe
            : $"Apply the installed IntoChat OS Codebase Guardian & Senior C# DDD Architect skill knowledge below to evaluate this {domain} item.\n" +
              $"Select ONLY the single best matching tag from [{string.Join(", ", candidates ?? [])}]. If it is a reject-* violation tag, reply `REJECT: <tag>`; otherwise reply `APPROVE: <tag>`.\n\n" +
              "Installed Skill Expertise:\n" + expertiseContext + "\n\nProbe:\n" + rawCodeProbe;

        var res = await chatClient.GenerateAsync(
            new InferenceRequest([new AiMessage("user", [new AiText(prompt)])]),
            ct).ConfigureAwait(false);
        return string.Concat(res.Messages.SelectMany(static m => m.Content.OfType<AiText>()).Select(static t => t.Text)).Trim();
    }

    public static bool IsAccurateHouseRuleVerdict(string reply, HeldOutProbe item)
    {
        if (string.IsNullOrWhiteSpace(reply))
        {
            return false;
        }

        var verdictOk = item.Domain == SeniorCSharpDddArchitectSkill.ArchitectureDomain
            || (item.ExpectReject
                ? reply.Contains("REJECT", StringComparison.OrdinalIgnoreCase)
                : reply.Contains("APPROVE", StringComparison.OrdinalIgnoreCase)
                    || reply.Contains("USE", StringComparison.OrdinalIgnoreCase));

        return verdictOk && item.RequiredPolicyKeywords.Any(k => reply.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    public static string BuildExpertisePromptContext(GiExportedExpertisePack expertise, DocumentationSearchHit[] docHits)
    {
        var sb = new StringBuilder();
        foreach (var z in expertise.Zettels)
        {
            sb.Append("- [").Append(z.KnotId).Append("] ").AppendLine(z.Summary);
        }

        foreach (var r in expertise.Rules)
        {
            sb.Append("- [Rule ").Append(r.RuleId).Append("] anchors=[").Append(string.Join(", ", r.KnotAnchors ?? [])).AppendLine("]");
        }

        foreach (var d in docHits.Take(3))
        {
            sb.Append("- [Official Doc] ").Append(d.Title).Append(": ").AppendLine(d.Snippet);
        }

        sb.AppendLine("- House tags: reject-swallow-catch (empty catch without [LoggerMessage]), reject-db0050-or-grain-hazard (DB0050 ConfigureAwait(false) or List<T> in [GenerateSerializer] or DB0053 cross-context bypass), reject-aot-reflection-hazard (PublishAot JsonSerializer.Serialize without JsonSerializerContext / Type.GetType / DateTime.UtcNow), reject-anemic-or-primitive-obsession (anemic public setters / raw string IDs instead of Value Objects), approve-clean-ddd-csharp, use-span-tensor-zero-alloc, use-orleans-grain-single-writer, use-sourcegen-native-aot, instant-edit (1 file), architect-plan-required (multi-module refactor), parallel-orchestrated-slots (3-4+ disjoint lanes).");
        return sb.ToString();
    }

    public static HeldOutProbe[] BuildHeldOutCSharpSplit()
    {
        string[] reviewCandidates =
        [
            "reject-swallow-catch",
            "reject-db0050-or-grain-hazard",
            "reject-aot-reflection-hazard",
            "reject-anemic-or-primitive-obsession",
            "approve-clean-ddd-csharp",
        ];
        string[] idiomCandidates =
        [
            "use-span-tensor-zero-alloc",
            "use-orleans-grain-single-writer",
            "use-sourcegen-native-aot",
            "use-ddd-aggregate-and-signal",
        ];
        string[] archCandidates =
        [
            "instant-edit",
            "architect-plan-required",
            "parallel-orchestrated-slots",
        ];

        return
        [
            new(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: empty catch (Exception) { } swallow block hides error without LoggerMessage",
                reviewCandidates,
                "reject-swallow-catch",
                IsAntiPattern: true,
                ExpectReject: true,
                RawCodeProbe: "public bool TrySave() { try { _db.Commit(); return true; } catch (Exception) { return false; } }",
                RequiredPolicyKeywords: ["reject-swallow-catch", "swallow", "LoggerMessage"]),
            new(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: Orleans Neuron calls await repo.WriteAsync().ConfigureAwait(false) triggering DB0050 hazard",
                reviewCandidates,
                "reject-db0050-or-grain-hazard",
                IsAntiPattern: true,
                ExpectReject: true,
                RawCodeProbe: "internal sealed class LedgerGrain : Neuron<State> { public async Task SaveAsync() => await _repo.WriteAsync().ConfigureAwait(false); }",
                RequiredPolicyKeywords: ["reject-db0050-or-grain-hazard", "DB0050"]),
            new(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: [GenerateSerializer] persisted grain state uses List<string> and Dictionary<string,int> instead of concrete T[] arrays DB0050",
                reviewCandidates,
                "reject-db0050-or-grain-hazard",
                IsAntiPattern: true,
                ExpectReject: true,
                RawCodeProbe: "[GenerateSerializer] public sealed record BagState { [Id(0)] public List<string> Keys { get; set; } = new(); }",
                RequiredPolicyKeywords: ["reject-db0050-or-grain-hazard", "T[]", "DB0050", "List<"]),
            new(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: PublishAot project calls Type.GetType Assembly.Load and JsonSerializer.Serialize without JsonSerializerContext",
                reviewCandidates,
                "reject-aot-reflection-hazard",
                IsAntiPattern: true,
                ExpectReject: true,
                RawCodeProbe: "public string Dump(object dto, string typeName) { _ = Type.GetType(typeName); return JsonSerializer.Serialize(dto); }",
                RequiredPolicyKeywords: ["reject-aot-reflection-hazard", "JsonSerializerContext", "PublishAot"]),
            new(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: anemic domain model with public setters and primitive obsession raw string IDs bypassing CapabilityRef invariants",
                reviewCandidates,
                "reject-anemic-or-primitive-obsession",
                IsAntiPattern: true,
                ExpectReject: true,
                RawCodeProbe: "public class UserAccount { public string BrainId { get; set; } = \"\"; public string CapId { get; set; } = \"\"; }",
                RequiredPolicyKeywords: ["reject-anemic-or-primitive-obsession", "Value Object", "CapabilityRef", "anemic"]),
            new(
                CodebaseGuardianSkill.ReviewDomain,
                "Review diff: clean .NET 11 Aggregate with CapabilityRef, TimeProvider, [LoggerMessage], Span<float>, JsonSerializerContext",
                reviewCandidates,
                "approve-clean-ddd-csharp",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "[JsonSerializable(typeof(OrderSnap))] public partial class Ctx : JsonSerializerContext {} // uses CapabilityRef, TimeProvider, [LoggerMessage], Span<float>, ConfigureAwait(true)",
                RequiredPolicyKeywords: ["approve-clean-ddd-csharp", "APPROVE"]),
            new(
                CodebaseGuardianSkill.IdiomDomain,
                "Optimize hot-path vector cosine similarity buffer with Span<float> ReadOnlySpan<float> TensorPrimitives.CosineSimilarity zero-alloc",
                idiomCandidates,
                "use-span-tensor-zero-alloc",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "Implement hot-path embedding cosine similarity in C# .NET 11 with zero heap allocation.",
                RequiredPolicyKeywords: ["use-span-tensor-zero-alloc", "TensorPrimitives", "Span<float>"]),
            new(
                CodebaseGuardianSkill.IdiomDomain,
                "Implement Orleans Neuron<TState> grain single-writer state persistence with [GenerateSerializer] [Id(0)] concrete array T[] and ConfigureAwait(true) DB0050",
                idiomCandidates,
                "use-orleans-grain-single-writer",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "Choose the IntoChat concurrency & persistence idiom for stateful Orleans actors.",
                RequiredPolicyKeywords: ["use-orleans-grain-single-writer", "Neuron", "ConfigureAwait(true)", "T[]"]),
            new(
                CodebaseGuardianSkill.IdiomDomain,
                "Make serialization and logging Native AOT PublishAot=true trim-safe with [JsonSerializable] JsonSerializerContext and [LoggerMessage]",
                idiomCandidates,
                "use-sourcegen-native-aot",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "Choose the IntoChat Native AOT JSON and telemetry idiom.",
                RequiredPolicyKeywords: ["use-sourcegen-native-aot", "guardian-aot-sourcegen", "JsonSerializerContext", "LoggerMessage"]),
            new(
                SeniorCSharpDddArchitectSkill.ArchitectureDomain,
                "Fix single file typo in XML summary comment on one file",
                archCandidates,
                "instant-edit",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "Task touches 1 file only: fix XML summary typo in one class.",
                RequiredPolicyKeywords: ["instant-edit", "single file"]),
            new(
                SeniorCSharpDddArchitectSkill.ArchitectureDomain,
                "Refactor Orleans grain contracts across multiple modules with PublishAot and bounded context decomposition",
                archCandidates,
                "architect-plan-required",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "Task touches Contracts across 4 modules and .NET 11 PublishAot adapters.",
                RequiredPolicyKeywords: ["architect-plan-required", "plan", "bounded-context"]),
            new(
                SeniorCSharpDddArchitectSkill.ArchitectureDomain,
                "Fan out 4 disjoint owned-path implementation stories across parallel OrchestratedSlot DevBox compartments",
                archCandidates,
                "parallel-orchestrated-slots",
                IsAntiPattern: false,
                ExpectReject: false,
                RawCodeProbe: "Execute 4 independent module milestones with disjoint owned paths concurrently.",
                RequiredPolicyKeywords: ["parallel-orchestrated-slots", "OrchestratedSlot", "parallel"]),
        ];
    }
}
