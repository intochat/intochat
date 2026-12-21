using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Hosting;

public sealed class QdrantAndLiveKitAppHostReferenceFacts
{
    [Fact]
    public void AddQdrant_and_AddLiveKit_auto_start_by_default()
    {
        var builder = DistributedApplication.CreateBuilder();
        var qdrant = builder.AddQdrant("qdrant");
        var livekit = builder.AddLiveKit("livekit");

        Assert.DoesNotContain(qdrant.Resource.Annotations, static a => a is ExplicitStartupAnnotation);
        Assert.DoesNotContain(livekit.Resource.Annotations, static a => a is ExplicitStartupAnnotation);
    }

    [Fact]
    public async Task WithReference_injects_qdrant_and_livekit_environment_variables()
    {
        var builder = DistributedApplication.CreateBuilder();
        var qdrant = builder.AddQdrant("qdrant");
        var livekit = builder.AddLiveKit("livekit");
        var target = builder.AddExecutable("kernel-a", "dotnet", ".")
            .WithReference(qdrant)
            .WithReference(livekit);

        var env = await EvaluateEnvironmentAsync(target.Resource);

        Assert.True(env.ContainsKey("ConnectionStrings__qdrant"));
        Assert.True(env.ContainsKey("Qdrant__Endpoint"));
        Assert.True(env.ContainsKey("ConnectionStrings__livekit"));
        Assert.Equal(livekit.Resource.PublicUrl, env["LiveKit__ServerUrl"]);
        Assert.True(env.ContainsKey("LiveKit__InternalUrl"));
        Assert.Equal(LiveKitResource.DefaultApiKey, env["LiveKit__ApiKey"]);
        Assert.Equal(LiveKitResource.DefaultApiSecret, env["LiveKit__ApiSecret"]);
    }

    [Fact]
    public async Task WithReference_skips_injection_when_resources_are_removed_in_run_mode()
    {
        var builder = DistributedApplication.CreateBuilder();
        var qdrant = builder.AddQdrant("qdrant");
        var livekit = builder.AddLiveKit("livekit");
        var target = builder.AddExecutable("kernel-a", "dotnet", ".")
            .WithReference(qdrant)
            .WithReference(livekit);

        builder.Resources.Remove(qdrant.Resource);
        builder.Resources.Remove(livekit.Resource);

        var env = await EvaluateEnvironmentAsync(target.Resource);

        Assert.False(env.ContainsKey("ConnectionStrings__qdrant"));
        Assert.False(env.ContainsKey("Qdrant__Endpoint"));
        Assert.False(env.ContainsKey("ConnectionStrings__livekit"));
        Assert.False(env.ContainsKey("LiveKit__InternalUrl"));
    }

    [Fact]
    public void UseProfile_DefaultsArtCraftToLocalContainer_WhenUnconfigured()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        _ = IntoChat.OS.AppHost.AppHostProfiles.AddIntoChatOS(builder, "os", IntoChat.OS.Modules.AI.Models.AIProfile.Local);

        Assert.Contains(builder.Resources.OfType<ContainerResource>(), static r => r.Name.EndsWith("artcraft-mcp", StringComparison.Ordinal));
    }

    [Fact]
    public void UseProfile_WithExplicitArtCraftOptOut_OmitsArtCraftContainer()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        builder.Configuration["IntoChatOS:Modules:artcraft:Enabled"] = "false";
        _ = IntoChat.OS.AppHost.AppHostProfiles.AddIntoChatOS(builder, "os", IntoChat.OS.Modules.AI.Models.AIProfile.Local);

        Assert.Empty(builder.Resources.OfType<ContainerResource>());
    }

    [Fact]
    public void InfrastructureBackingBuilder_SupportsEmbeddedAndContainerOnlyProcessGuard()
    {
        var infra = new InfrastructureBackingBuilder()
            .Postgres(ResourceBacking.LocalProcess)
            .ClickHouse(ResourceBacking.Embedded)
            .ArtCraft(ResourceBacking.Embedded);

        Assert.Equal(ResourceBacking.LocalProcess, infra.Policies["postgres"].Backing);
        Assert.Equal(ResourceBacking.Embedded, infra.Policies["clickhouse"].Backing);
        Assert.Equal(ResourceBacking.Embedded, infra.Policies["artcraft"].Backing);
        _ = Assert.Throws<ArgumentException>(() => infra.Sandbox(ResourceBacking.LocalProcess));
        _ = Assert.Throws<ArgumentException>(() => infra.Playwright(ResourceBacking.LocalProcess));
        _ = Assert.Throws<ArgumentException>(() => infra.Azurite(ResourceBacking.LocalProcess));
    }

    private static async Task<Dictionary<string, object>> EvaluateEnvironmentAsync(IResource resource)
    {
        var env = new Dictionary<string, object>(StringComparer.Ordinal);
        var context = new EnvironmentCallbackContext(new DistributedApplicationExecutionContext(DistributedApplicationOperation.Run), resource, env);
        foreach (var annotation in resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await annotation.Callback(context);
        }

        return env;
    }
}
