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
