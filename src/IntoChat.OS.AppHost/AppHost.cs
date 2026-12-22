using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.Aspire.Hosting;
using IntoChat.CiRunners.Hosting;
using IntoChat.OS.AppHost;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Aspire.Hosting;
using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);
builder.AddIntoChatOSPipelines();

var postgres = TryAddPostgres(builder);
var qdrant = TryAddQdrant(builder);
var livekit = TryAddLiveKit(builder);

if (IsFeatureEnabled(builder.Configuration, "IntoChatOS:Modules:devcontainers:Enabled", "IntoChatOS:DevContainers:Enabled"))
{
    _ = builder.AddDevContainerOrchestrator();
}

if (IsFeatureEnabled(builder.Configuration, "IntoChatOS:Modules:ci-runners:Enabled", "IntoChatOS:CiRunners:Enabled"))
{
    _ = builder.AddSelfHostedCiRunners();
}

var brain = builder.AddDigitalBrain("os", AIProfile.SovereignJarvis);
var replicas = ResolveReplicas(builder.Configuration, out var isCluster);
var kernels = builder.AddIntoChatKernelCluster(brain.Os, "../IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj", replicas)
    .Select(k => AttachOptionalReferences(k.WithSovereignDeveloperCommands(), postgres, qdrant, livekit))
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
    _ = AttachOptionalReferences(
        builder.AddIntoChatKernelCandidate(brain.Os, "../IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj"),
        postgres,
        qdrant,
        livekit);
}

builder.Build().Run();

static IResourceBuilder<PostgresDatabaseResource>? TryAddPostgres(IDistributedApplicationBuilder builder)
{
    if (!IsFeatureEnabled(builder.Configuration, "IntoChatOS:Modules:postgres:Enabled", "IntoChatOS:Postgres:Enabled"))
    {
        return null;
    }

    var server = builder.AddPostgres("postgres")
        .WithDataVolume("intochat-postgres-data")
        .WithPgAdmin();
    return server.AddDatabase("intochat-postgres");
}

static IResourceBuilder<QdrantResource>? TryAddQdrant(IDistributedApplicationBuilder builder)
{
    if (!IsFeatureEnabled(builder.Configuration, "IntoChatOS:Modules:qdrant:Enabled", "IntoChatOS:Qdrant:Enabled"))
    {
        return null;
    }

    var qdrant = builder.AddQdrant("qdrant");
    if (string.Equals(builder.Configuration["IntoChatOS:Qdrant:ExplicitStart"], "true", StringComparison.OrdinalIgnoreCase))
    {
        qdrant.WithExplicitStart();
    }

    return qdrant;
}

static IResourceBuilder<LiveKitResource>? TryAddLiveKit(IDistributedApplicationBuilder builder)
{
    if (!IsFeatureEnabled(builder.Configuration, "IntoChatOS:Modules:livekit:Enabled", "IntoChatOS:LiveKit:Enabled"))
    {
        return null;
    }

    var livekit = builder.AddLiveKit("livekit");
    if (string.Equals(builder.Configuration["IntoChatOS:LiveKit:ExplicitStart"], "true", StringComparison.OrdinalIgnoreCase))
    {
        livekit.WithExplicitStart();
    }

    return livekit;
}

static bool IsFeatureEnabled(IConfiguration config, string primaryKey, string secondaryKey)
{
    var raw = config[primaryKey] ?? config[secondaryKey];
    return !string.Equals(raw?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
}

static string[] ResolveReplicas(IConfiguration config, out bool isCluster)
{
    isCluster = string.Equals(config["IntoChatOS:Cluster"], "true", StringComparison.OrdinalIgnoreCase);
    var hasExplicit = !string.IsNullOrWhiteSpace(config[AspireModuleHosting.KernelReplicasKey])
        || config.GetSection(AspireModuleHosting.KernelReplicasKey).GetChildren().Any();
    return hasExplicit
        ? AspireModuleHosting.ResolveKernelInstances(config)
        : isCluster
            ? AspireModuleHosting.SovereignClusterInstances
            : ["a"];
}

static IResourceBuilder<TResource> AttachOptionalReferences<TResource>(
    IResourceBuilder<TResource> resource,
    IResourceBuilder<PostgresDatabaseResource>? postgres,
    IResourceBuilder<QdrantResource>? qdrant,
    IResourceBuilder<LiveKitResource>? livekit)
    where TResource : IResourceWithEnvironment, IResourceWithWaitSupport
{
    if (postgres is not null) { resource = resource.WithReference(postgres).WaitFor(postgres); }
    if (qdrant is not null) { resource = resource.WithReference(qdrant); }
    if (livekit is not null) { resource = resource.WithReference(livekit); }
    return resource;
}
