using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Components;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Capabilities;
using IntoChat.OS;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Media;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Pricing;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Calls.Presentation;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using IntoChat.OS.Runtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Orleans.Hosting;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Modules.AI;

[DigitalBrain.Modules.Module(ModuleName)]
public sealed class AIModule : DigitalBrain.Modules.Module, IHttpModule
{
    public static System.Reflection.Assembly? Contracts { get; } = typeof(IntoChat.OS.Modules.AI.Agents.Context.IAgentContext).Assembly;

    public static IntegrationSchema[] Integrations => AiIntegrations.All;
    public static IntegrationSchema OpenAIIntegration => AiIntegrations.OpenAI;
    public static IntegrationSchema OpenRouterIntegration => AiIntegrations.OpenRouter;
    public static IntegrationSchema AzureFoundryIntegration => AiIntegrations.AzureFoundry;
    public static IntegrationSchema TypeSafeIntegration => AiIntegrations.TypeSafe;
    public static ConnectorDefinition[] Connectors => ModelConnectors.All;

    internal const string ModuleName = "ai";

    // R4-04: what the module needs from its host. Registrations of neurons that are still grains stay here.
    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [DigitalBrain.Modules.Setting.Of<AIOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId(ModuleName)))],
        Secrets: []);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddLogging();
        var homeRoot = configuration[IntoChatOSNames.HomeKey];
        var vectorRoot = IntoChat.OS.Host.Strategies.SovereignHome.IsAmnesicToken(homeRoot)
            ? null
            : Path.Combine(
                homeRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat"),
                "vectors");
        var sovereignHome = IntoChat.OS.Host.Strategies.SovereignHome.Resolve(configuration);
        services.TryAddSingleton(sovereignHome);
        services.TryAddSingleton(static _ => new DigitalBrain.Graph.ProcrustesCompassAligner());
        services.TryAddSingleton(sp => new IntoChat.OS.Host.Storage.SlabBrainVectorStore(
            sp.GetService<IntoChat.OS.Host.Strategies.SovereignHome>() ?? sovereignHome,
            sp.GetService<DigitalBrain.Identity.Local.Custody.IMasterKeyCustody>()));
        services.TryAddSingleton<DigitalBrain.State.IBrainVectorStore>(static sp =>
            sp.GetRequiredService<IntoChat.OS.Host.Storage.SlabBrainVectorStore>());
        services.TryAddSingleton(sp => new IntoChat.OS.Host.Storage.SovereignGraphBCsrStore(
            sp.GetService<IntoChat.OS.Host.Strategies.SovereignHome>() ?? sovereignHome,
            sp.GetService<DigitalBrain.Identity.Local.Custody.IMasterKeyCustody>()));
        services.TryAddSingleton<DigitalBrain.State.IBrainCasStore>(sp =>
            new IntoChat.OS.Host.Storage.SealedCasBlobStore(
                sp.GetService<IntoChat.OS.Host.Strategies.SovereignHome>() ?? sovereignHome,
                sp.GetService<DigitalBrain.Identity.Local.Custody.IMasterKeyCustody>()));
        services.TryAddSingleton<IMemoryEmbedder>(sp => new HybridMemoryEmbedder(
            sp.GetServices<IntoChat.OS.Modules.Devices.ILocalRuntime>(),
            sp,
            sp.GetRequiredService<ILogger<HybridMemoryEmbedder>>()));
        services.TryAddSingleton<LocalHybridVectorMemoryIndex>(sp =>
            new LocalHybridVectorMemoryIndex(
                vectorRoot,
                sp.GetRequiredService<IMemoryEmbedder>(),
                sp.GetRequiredService<DigitalBrain.State.IBrainVectorStore>(),
                sp.GetRequiredService<DigitalBrain.Graph.ProcrustesCompassAligner>(),
                sp.GetService<DigitalBrain.Identity.Local.Custody.IMasterKeyCustody>(),
                sp.GetRequiredService<ILogger<LocalHybridVectorMemoryIndex>>()));
        services.TryAddSingleton<IVectorMemoryIndex>(sp =>
            new QdrantHybridVectorMemoryIndex(
                sp.GetRequiredService<LocalHybridVectorMemoryIndex>(),
                sp.GetRequiredService<IMemoryEmbedder>(),
                sp.GetService<IQdrant>(),
                sp.GetService<IConfiguration>() ?? configuration,
                sp.GetRequiredService<ILogger<QdrantHybridVectorMemoryIndex>>()));

        var options = AIOptionsRuntime.Read(configuration);

        DigitalBrain.Invocation.RuntimeProtocol.Register(Conversations.ConversationJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(WorkJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(AiInferenceJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(AiModuleWebJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(AttachmentJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.OS.Modules.AI.Browser.Presentation.BrowserEndpointsJsonContext.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.OS.Modules.Devices.DevicesHttpJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(TalkJson.Default);
        DigitalBrain.Runtime.Orleans.BrainStorageHosting.AddJournalFormatResolver(services, WorkJsonContext.Default);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ICredentialResolver, LayeredCredentialResolver>();
        services.TryAddSingleton<IAiCredentials>(sp =>
            sp.GetService<IModuleIntegrations<AIModule>>() is { } integrations
                ? new RegistrationCredentials(
                    integrations,
                    sp.GetRequiredService<TimeProvider>(),
                    sp.GetService<IntoChat.OS.Modules.Identity.Contracts.Entries.IBrainProviderKeys>(),
                    sp.GetService<EdgeAuthority>(),
                    sp.GetService<ICredentialResolver>())
                : new FixedAiCredentials());
        services.TryAddSingleton<BrainKeyAvailability>();
        services.TryAddSingleton<ProviderPublicEndpoints>();
        services.TryAddSingleton<ModelsDevRegistry>();
        services.AddHostedService<ModelsDevSyncService>();
        services.TryAddSingleton<IntoChat.OS.Modules.AI.Browser.Infrastructure.BrowserSessionRegistry>();
        services.TryAddSingleton<IPriceList, ModelPriceList>();
        AIClients.Add(services);
        services.AddHttpClient();
        // The System One endpoint is the person's integration setting: guarded like every other provider endpoint.
        services.AddOsEgressHost(configuration);
        services.AddEgressClient(HttpSystemOne.HttpClientName, EgressPolicy.LoopbackAllowed);
        services.AddEgressClient(LiveKitMediaRoomAdapter.HttpClientName, EgressPolicy.LoopbackAllowed);
        services.AddEgressClient(Connections.InferenceConnectionNeuron.HttpClientName, EgressPolicy.LoopbackAllowed);
        services.TryAddSingleton<Connections.InferenceConnectionClients>();
        services.TryAddSingleton<HttpSystemOne>();
        services.TryAddSingleton<ModelCatalog>();
        services.TryAddSingleton<LocalModelReadinessProbe>(static sp => new LocalModelReadinessProbe(sp));
        services.TryAddSingleton<Perception.EntityPerceptionService>();
        services.TryAddSingleton<IModelRoleClients, ModelRoleClients>();
        services.TryAddSingleton<Workflows.IOfferedWorkflows, Workflows.OfferedWorkflows>();
        services.TryAddSingleton<NeuronSurface>();
        services.AddSingleton<ICapabilitySource, AiModelCapabilities>();
        var topology = configuration[IntoChatOSNames.TopologyKey];
        AIClients.AddImageGeneration(services, options, topology);
        services.TryAddSingleton<IAudioConverter, OggOpusToWavConverter>();
        services.TryAddSingleton<FileAttachmentStore>();
        services.TryAddSingleton<SharedAttachmentRelay>();
        services.TryAddSingleton<TalkTicketStore>();
        services.TryAddSingleton<IVoiceClients, VoiceClients>();
        services.TryAddSingleton<IntoChat.OS.Modules.AI.Calls.Domain.CallAuthority>(sp => new IntoChat.OS.Modules.AI.Calls.Domain.CallAuthority(
            sp.GetService<IFriendCheck>(),
            sp.GetService<TimeProvider>()));
        services.TryAddSingleton<ICallRoomRepository, NeuronCallRoomRepository>();
        services.TryAddSingleton<LiveKitMediaRoomAdapter>();
        services.TryAddSingleton<MeshDirectCallSignalBroker>();
        services.TryAddSingleton<ICallTransport>(static sp => sp.GetRequiredService<LiveKitMediaRoomAdapter>());
        services.TryAddSingleton<IMediaRoomPort>(static sp => sp.GetRequiredService<LiveKitMediaRoomAdapter>());
        services.TryAddSingleton<InoLiveKitSessionHost>();
        services.TryAddSingleton<IInoCallAgentHost>(static sp => sp.GetRequiredService<InoLiveKitSessionHost>());
        services.TryAddSingleton<JoinCallHandler>();
        services.TryAddSingleton<StartCallHandler>();
        services.TryAddSingleton<CallArchiveGateway>();
        services.TryAddSingleton<CallMemoryIndexer>();
        services.TryAddSingleton<CallRecordRecorder>();
        services.TryAddSingleton<CallArchiveSync>();
        services.AddHealthChecks().AddCheck<LiveKitHealthCheck>("livekit", tags: ["ready"]);
        services.TryAddSingleton<Conversations.IConversationMigrationService, Conversations.ConversationMigrationService>();
        services.TryAddSingleton<IntoChat.OS.Modules.Flutter.Conversations.IConversationTurnRouter, Conversations.DirectConversationTurnRouter>();
        services.TryAddSingleton<Resonance.SandboxedRuleExpressionEvaluator>();
        services.TryAddSingleton<DigitalBrain.Hosting.IRuleExpressionEvaluator>(static sp => sp.GetRequiredService<Resonance.SandboxedRuleExpressionEvaluator>());
        services.TryAddSingleton<Resonance.BrainResonanceCoordinator>(static sp =>
        {
            var coordinator = new Resonance.BrainResonanceCoordinator(
                sp.GetService<DigitalBrain.State.IBrainVectorStore>(),
                sp.GetService<DigitalBrain.State.IBrainGraphStore>(),
                sp.GetService<TimeProvider>(),
                sp.GetService<IntoChat.OS.Host.Storage.SovereignGraphBCsrStore>(),
                sp.GetService<DigitalBrain.State.IBrainCasStore>(),
                sp.GetService<Resonance.SandboxedRuleExpressionEvaluator>(),
                sp.GetService<DigitalBrain.Graph.ProcrustesCompassAligner>())
            {
                HostResolver = brain =>
                {
                    if (sp.GetService<global::Orleans.IGrainFactory>() is null
                        || sp.GetService<DigitalBrain.Access.EdgeAuthority>() is not { } authority)
                    {
                        return null;
                    }

                    var wire = DigitalBrain.Runtime.Orleans.Hosting.NeuronProxyHosting.CallAs<Resonance.Application.IBrainMindWire>(
                        sp,
                        new DigitalBrain.NeuronId(brain, Resonance.Application.BrainMindNeuron.NeuronType, Resonance.Application.BrainMindNeuron.DefaultKey),
                        authority.Module("ai.resonance", brain));
                    return new Resonance.Application.BrainMindWireHost(wire, brain);
                },
            };
            return coordinator;
        });
    }

    // The calling brain's model list for the shell's model picker; never endpoints or secrets. The
    // brain is the edge's stamped caller; without one the list is the deployment's.
    public void Configure(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/ai/models", async (HttpContext http, INeuronProxies brain) => Results.Ok(await brain.Get<IModelCatalog>(
            CatalogKey(StampedCaller(http))).List()));
        endpoints.MapGet("/ai/models/readiness", async (HttpContext http, LocalModelReadinessProbe readiness, CancellationToken ct) =>
        {
            if (StampedCaller(http) is not { } caller)
            {
                return Results.Unauthorized();
            }

            if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var snapshot = await readiness.ProbeAsync(caller.Brain, ct).ConfigureAwait(false);
            return Results.Json(snapshot, AiModuleWebJsonContext.Default.LocalModelReadinessSnapshot);
        });
        endpoints.MapGet("/ai/gi/scorecard", async (HttpContext http, Resonance.BrainResonanceCoordinator coordinator, CancellationToken ct) =>
        {
            if (StampedCaller(http) is not { } caller)
            {
                return Results.Unauthorized();
            }

            if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var mind = coordinator.HostFor(caller.Brain);
            await mind.EnsureHydratedAsync(caller.Brain, ct).ConfigureAwait(false);
            return Results.Json(await mind.GetReadinessScorecard(caller.Brain).ConfigureAwait(false), AiModuleWebJsonContext.Default.JarvisReadinessScorecard);
        });
        endpoints.MapPost("/ai/gi/sleep", async (HttpContext http, Resonance.BrainResonanceCoordinator coordinator, CancellationToken ct) =>
        {
            if (StampedCaller(http) is not { } caller)
            {
                return Results.Unauthorized();
            }

            if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var report = await coordinator.HostFor(caller.Brain).RunSleepConsolidationAsync(caller.Brain, ct: ct).ConfigureAwait(false);
            return Results.Json(report, AiModuleWebJsonContext.Default.SleepConsolidationReport);
        });
        endpoints.MapGet("/ai/gi/skills/export", async (HttpContext http, Resonance.BrainResonanceCoordinator coordinator, CancellationToken ct) =>
        {
            if (StampedCaller(http) is not { } caller)
            {
                return Results.Unauthorized();
            }

            if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var mind = coordinator.HostFor(caller.Brain);
            await mind.EnsureHydratedAsync(caller.Brain, ct).ConfigureAwait(false);
            return Results.Json(await mind.ExportPromotedSkillBundle(caller.Brain).ConfigureAwait(false), AiModuleWebJsonContext.Default.PromotedSkillMeshBundle);
        });
        endpoints.MapPost("/ai/gi/skills/import", async (HttpContext http, Resonance.BrainResonanceCoordinator coordinator, CancellationToken ct) =>
        {
            if (StampedCaller(http) is not { } caller)
            {
                return Results.Unauthorized();
            }

            if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var bundle = await System.Text.Json.JsonSerializer.DeserializeAsync(http.Request.Body, AiModuleWebJsonContext.Default.PromotedSkillMeshBundle, ct).ConfigureAwait(false);
            if (bundle is null)
            {
                return Results.BadRequest();
            }

            var imported = await coordinator.HostFor(caller.Brain).ImportPromotedSkillBundleAsync(caller.Brain, bundle, ct).ConfigureAwait(false);
            return Results.Ok(imported);
        });
        endpoints.MapCallsEndpoints();
        MeshDirectCallSignalBroker.MapEndpoints(endpoints);
        IntoChat.Mesh.Presentation.LanMeshEndpoints.MapEndpoints(endpoints);
        IntoChat.OS.Modules.AI.Browser.Presentation.BrowserEndpoints.MapEndpoints(endpoints);
        endpoints.MapPost("/ai/transcriptions", async http =>
        {
            var result = await TranscribeAsync(
                http,
                http.RequestServices.GetRequiredService<IVoiceClients>(),
                http.RequestServices.GetService<IAudioConverter>(),
                http.RequestAborted).ConfigureAwait(false);
            await result.ExecuteAsync(http).ConfigureAwait(false);
        });
        endpoints.MapPost("/ai/speech", async (
            HttpContext http,
            IVoiceClients clients,
            ILogger<TalkEvent> logger,
            CancellationToken ct) =>
        {
            var result = await SpeechEndpoint.HandleAsync(
                http,
                clients,
                ct,
                logger).ConfigureAwait(false);
            await result.ExecuteAsync(http).ConfigureAwait(false);
        });
        endpoints.MapPost("/ai/attachments", async (
            HttpContext http,
            FileAttachmentStore store,
            IVoiceClients voiceClients,
            IAudioConverter? audioConverter,
            DigitalBrain.Capabilities.Secrets.ISecretRedactor? redactor,
            ILogger<FileAttachmentStore> logger,
            CancellationToken ct) =>
        {
            var result = await AttachmentEndpoints.UploadAsync(
                http,
                store,
                voiceClients,
                audioConverter,
                redactor,
                ct,
                logger).ConfigureAwait(false);
            await result.ExecuteAsync(http).ConfigureAwait(false);
        }).WithMetadata(new RequestSizeLimitAttribute(AttachmentEndpoints.MaxUploadRequestBytes));
        AttachmentEndpoints.MapChunkedUpload(endpoints);
        endpoints.MapGet("/ai/attachments/{id}", async (HttpContext http, string id) =>
        {
            var result = await AttachmentEndpoints.DownloadAsync(
                http,
                id,
                http.RequestServices.GetRequiredService<FileAttachmentStore>(),
                http.RequestAborted).ConfigureAwait(false);
            await result.ExecuteAsync(http).ConfigureAwait(false);
        });
        endpoints.MapGet("/ai/attachments/blob/{blobId}", async (HttpContext http, string blobId) =>
        {
            var result = await AttachmentEndpoints.DownloadSharedBlobAsync(
                http,
                blobId,
                http.RequestServices.GetRequiredService<SharedAttachmentRelay>(),
                http.RequestAborted).ConfigureAwait(false);
            await result.ExecuteAsync(http).ConfigureAwait(false);
        });
        endpoints.MapPost("/ai/talk/ticket", async http =>
        {
            var result = await TalkEndpoint.MintTicketAsync(
                http,
                http.RequestServices.GetRequiredService<TalkTicketStore>(),
                http.RequestAborted).ConfigureAwait(false);
            await result.ExecuteAsync(http).ConfigureAwait(false);
        });
        endpoints.Map("/ai/talk", (
            HttpContext http,
            INeuronProxies brain,
            IVoiceClients voice,
            IIntoChatOSBrains brains,
            ILoggerFactory loggerFactory,
            CancellationToken ct) => TalkEndpoint.Run(
            http,
            brain,
            voice,
            brains,
            ct,
            loggerFactory))
            .AllowAnonymous()
            .WithMetadata(IntoChat.OS.Host.Http.OptionalSessionMetadata.Instance);
    }

    internal static Caller? StampedCaller(HttpContext http) => http.RequestServices.GetService<ICallerAmbient>()?.Current;

    private static readonly HashSet<string> OggExtensions = new(StringComparer.OrdinalIgnoreCase) { ".ogg", ".oga", ".opus" };

    private static async Task<IResult> TranscribeAsync(
        HttpContext http,
        IVoiceClients clients,
        IAudioConverter? audioConverter,
        CancellationToken ct)
    {
        if (StampedCaller(http) is not { } caller)
        {
            return Results.Unauthorized();
        }

        if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        byte[] audioBytes;
        string mediaType;
        string fileName;
        try
        {
            (audioBytes, mediaType, fileName) = await ReadAudioUploadAsync(http.Request, ct).ConfigureAwait(false);
        }
        catch (ArgumentException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (InvalidDataException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest);
        }

        var voice = await clients.Hear(caller.Brain.Value, ct).ConfigureAwait(false);
        if (voice.Client is null)
        {
            return Results.Problem(
                voice.Unavailable ?? "Speech recognition is unavailable.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        using var client = voice.Client;
        string? tempInput = null;
        string? tempWav = null;
        try
        {
            Stream audioStream;
            if (IsOggOrOpus(fileName, mediaType) && audioConverter is not null)
            {
                var ext = Path.GetExtension(fileName);
                if (string.IsNullOrWhiteSpace(ext)) { ext = ".ogg"; }
                tempInput = Path.Combine(Path.GetTempPath(), $"db_voice_{Guid.NewGuid():N}{ext}");
                await File.WriteAllBytesAsync(tempInput, audioBytes, ct).ConfigureAwait(false);
                tempWav = audioConverter.ConvertToWav(tempInput);
                audioStream = File.OpenRead(tempWav);
            }
            else
            {
                audioStream = new MemoryStream(audioBytes, writable: false);
            }

            await using (audioStream.ConfigureAwait(false))
            {
                var speechOptions = new SpeechToTextOptions { ModelId = voice.Model?.Value };
                var response = await client.GetTextAsync(audioStream, speechOptions, ct).ConfigureAwait(false);
                var text = response.Text?.Trim() ?? string.Empty;
                if (text.Length > 1_000_000)
                {
                    return Results.Problem("Transcription exceeds the response limit.", statusCode: StatusCodes.Status409Conflict);
                }

                var model = !string.IsNullOrWhiteSpace(response.ModelId)
                    ? response.ModelId
                    : voice.Model?.Value ?? string.Empty;
                return Results.Json(new TranscriptionResponse(text, model), TalkJson.Default.TranscriptionResponse);
            }
        }
        catch (NotSupportedException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (ArgumentException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (UnauthorizedAccessException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status403Forbidden);
        }
        catch (InvalidOperationException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status409Conflict);
        }
        finally
        {
            if (tempWav is not null && File.Exists(tempWav)) { File.Delete(tempWav); }
            if (tempInput is not null && File.Exists(tempInput)) { File.Delete(tempInput); }
        }
    }

    private static bool IsOggOrOpus(string fileName, string mediaType)
        => OggExtensions.Contains(Path.GetExtension(fileName))
            || string.Equals(mediaType, "audio/ogg", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, "audio/opus", StringComparison.OrdinalIgnoreCase);

    private static async Task<(byte[] Bytes, string MediaType, string FileName)> ReadAudioUploadAsync(
        HttpRequest request,
        CancellationToken ct)
    {
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(ct).ConfigureAwait(false);
            var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
            if (file is null || file.Length == 0)
            {
                throw new ArgumentException("Audio payload must contain between 1 byte and 8 MiB.");
            }
            if (file.Length > MediaNeuron.MaxPayloadBytes)
            {
                throw new ArgumentException("Media must contain between 1 byte and 8 MiB.");
            }

            var formFileName = string.IsNullOrWhiteSpace(file.FileName) ? "voice.wav" : file.FileName.Trim();
            ValidateFileName(formFileName);
            await using var stream = file.OpenReadStream();
            var bytes = await ReadBoundedBytesAsync(stream, MediaNeuron.MaxPayloadBytes, ct).ConfigureAwait(false);
            var mediaType = NormalizeMediaType(file.ContentType);
            return (bytes, mediaType, formFileName);
        }

        var rawFileName = request.Query.TryGetValue("fileName", out var fileNameValues)
            && !string.IsNullOrWhiteSpace(fileNameValues.FirstOrDefault())
            ? fileNameValues.First()!.Trim()
            : "voice.wav";
        ValidateFileName(rawFileName);
        var rawBytes = await ReadBoundedBytesAsync(request.Body, MediaNeuron.MaxPayloadBytes, ct).ConfigureAwait(false);
        return (rawBytes, NormalizeMediaType(request.ContentType), rawFileName);
    }

    private static void ValidateFileName(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (fileName.Length > 255 || fileName.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new ArgumentException("Supply a filename without a path.");
        }
    }

    private static string NormalizeMediaType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return "audio/wav";
        }

        var semicolon = contentType.IndexOf(';', StringComparison.Ordinal);
        var trimmed = (semicolon >= 0 ? contentType[..semicolon] : contentType).Trim();
        return trimmed.Length > 0 ? trimmed : "audio/wav";
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[16 * 1024];
        var total = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                throw new ArgumentException("Media must contain between 1 byte and 8 MiB.");
            }

            ms.Write(buffer, 0, read);
        }

        if (total == 0)
        {
            throw new ArgumentException("Media must contain between 1 byte and 8 MiB.");
        }

        return ms.ToArray();
    }

    // A caller stamped without a valid brain (or no caller) gets the deployment's list, not a 500.
    internal static string CatalogKey(Caller? caller)
        => caller is { For.Account.Length: > 0 } && BrainScope.IsValidId(caller.Brain.Value)
            ? IModelCatalog.Key(caller.Brain.Value) : IModelCatalog.DeploymentKey;
}
