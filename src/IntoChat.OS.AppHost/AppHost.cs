using IntoChat.Aspire.Hosting;
using IntoChat.CiRunners.Hosting;
using IntoChat.OS.AppHost;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);
builder.AddIntoChatOSPipelines();

var qdrant = builder.AddQdrant("qdrant");
if (string.Equals(builder.Configuration["IntoChatOS:Qdrant:ExplicitStart"], "true", StringComparison.OrdinalIgnoreCase))
{
    qdrant.WithExplicitStart();
}

var livekit = builder.AddLiveKit("livekit");
if (string.Equals(builder.Configuration["IntoChatOS:LiveKit:ExplicitStart"], "true", StringComparison.OrdinalIgnoreCase))
{
    livekit.WithExplicitStart();
}
var orchestrator = builder.AddDevContainerOrchestrator();
var ciRunners = builder.AddSelfHostedCiRunners();

var brain = builder.AddDigitalBrain("os", AIProfile.SovereignJarvis);

var isCluster = string.Equals(builder.Configuration["IntoChatOS:Cluster"], "true", StringComparison.OrdinalIgnoreCase);
var hasExplicitReplicas = !string.IsNullOrWhiteSpace(builder.Configuration[AspireModuleHosting.KernelReplicasKey])
    || builder.Configuration.GetSection(AspireModuleHosting.KernelReplicasKey).GetChildren().Any();

var replicas = hasExplicitReplicas
    ? AspireModuleHosting.ResolveKernelInstances(builder.Configuration)
    : isCluster
        ? AspireModuleHosting.SovereignClusterInstances
        : ["a"];

var kernels = builder.AddIntoChatKernelCluster(brain.Os, "../IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj", replicas)
    .Select(k => k.WithSovereignDeveloperCommands().WithReference(qdrant).WithReference(livekit))
    .ToArray();

if (isCluster || kernels.Length > 1)
{
    builder.AddIntoChatGateway(brain.Os, [.. kernels]);
}
else if (kernels.Length == 1)
{
    brain.Os.WithShellFront(builder.CreateResourceBuilder<IResourceWithEndpoints>(kernels[0].Resource));
}

if (string.Equals(builder.Configuration["IntoChatOS:Dev:PeerLab"], "true", StringComparison.OrdinalIgnoreCase))
{
    builder.AddExplicitPeerFriendBrain("peer-friend");
}

if (CandidateHosting.ShouldStartCandidate(builder))
{
    builder.AddIntoChatKernelCandidate(brain.Os, "../IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj")
        .WithReference(qdrant)
        .WithReference(livekit);
}

builder.Build().Run();
