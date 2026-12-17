using IntoChat.Aspire.Hosting;
using IntoChat.CiRunners.Hosting;
using IntoChat.OS.AppHost;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Models;

var builder = DistributedApplication.CreateBuilder(args);
builder.AddIntoChatOSPipelines();

// Zero-Docker Native by default: EmbeddedSovereign SQLite WAL + RelateDB + SIMD Vector Slab + Direct /ai/talk voice!
// Optional heavy containers (Qdrant, LiveKit, DevContainer Orchestrator) are registered with .WithExplicitStart() so they never block cold boot
// or require Docker Desktop unless started on demand from the Aspire Dashboard.
var qdrant = builder.AddQdrant("qdrant").WithExplicitStart();
var livekit = builder.AddLiveKit("livekit").WithExplicitStart();
var orchestrator = builder.AddDevContainerOrchestrator();
var ciRunners = builder.AddSelfHostedCiRunners();

var isLocalTopology = string.Equals(
    builder.Configuration["IntoChatOS:Topology"],
    "local",
    StringComparison.OrdinalIgnoreCase);

var brain = isLocalTopology
    ? builder.AddDigitalBrain("os", AIProfile.SovereignJarvis)
    : builder.AddDigitalBrain("os", AIProfile.SovereignJarvis)
        .WithFast(KnownModels.DeepSeekV41Flash)
        .WithBalanced(KnownModels.DeepSeekV41Flash)
        .WithReasoning(KnownModels.DeepSeekV41Flash)
        .WithCompass(KnownModels.TextEmbedding3Small);

var replicas = !string.IsNullOrWhiteSpace(builder.Configuration[AspireModuleHosting.KernelReplicasKey])
    || builder.Configuration.GetSection(AspireModuleHosting.KernelReplicasKey).GetChildren().Any()
    ? AspireModuleHosting.ResolveKernelInstances(builder.Configuration)
    : AspireModuleHosting.SovereignClusterInstances;
var kernels = builder.AddIntoChatKernelCluster(brain.Os, "../IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj", replicas)
    .Select(k => k.WithSovereignDeveloperCommands())
    .ToArray();

builder.AddIntoChatGateway(brain.Os, [.. kernels]);

if (string.Equals(builder.Configuration["IntoChatOS:Dev:PeerLab"], "true", StringComparison.OrdinalIgnoreCase))
{
    builder.AddExplicitPeerFriendBrain("peer-friend");
}

// Isolated candidate runtime on :5082 for the verify-candidate loop. Opt-in (IntoChatOS:Candidate:Enabled=true) and
// WithExplicitStart() so the stable kernel on :5080 and the owner's real brain are never touched or slowed down.
if (CandidateHosting.ShouldStartCandidate(builder))
{
    builder.AddIntoChatKernelCandidate(brain.Os, "../IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj");
}

builder.Build().Run();
