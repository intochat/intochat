using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Aspire.Hosting.Tests.Unit;

public sealed class HostEnvironmentFacts
{
    [Fact]
    public async Task TheHostingEnvironmentNamesTheSiloProcessEnvironment()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        builder.Configuration[IntoChatOSHostingOptions.EnvironmentKey] = "Production";
        var brain = builder.AddIntoChatOSBrain("modules", new IntoChatOSHostingOptions());
        var silo = builder.AddExecutable("silo", "unused", ".").WithReference(brain);
        var environment = new Dictionary<string, object>();
        var context = new EnvironmentCallbackContext(builder.ExecutionContext, silo.Resource, environment, TestContext.Current.CancellationToken);
        foreach (var callback in silo.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>()) { await callback.Callback(context); }
        Assert.Equal("Production", environment["ASPNETCORE_ENVIRONMENT"]);
        Assert.Equal("Production", environment["DOTNET_ENVIRONMENT"]);
    }

    [Fact]
    public async Task AddIntoChatOSContainer_ConfiguresHttpEndpointHealthCheckAndHelpers()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        var container = builder.AddIntoChatOSContainer("os", httpPort: 5080)
            .WithBootstrapOwner("operator", "bootstrap-secret")
            .WithTopology("cloud");

        Assert.Equal("ghcr.io/intochat/os", container.Resource.Annotations.OfType<ContainerImageAnnotation>().Single().Image);
        Assert.Equal("latest", container.Resource.Annotations.OfType<ContainerImageAnnotation>().Single().Tag);

        var endpoint = Assert.Single(container.Resource.Annotations.OfType<EndpointAnnotation>(), e => e.Name == "http");
        Assert.Equal(5080, endpoint.Port);
        Assert.Equal(8080, endpoint.TargetPort);

        var healthCheck = Assert.Single(container.Resource.Annotations.OfType<HealthCheckAnnotation>());
        Assert.NotNull(healthCheck.Key);

        var environment = new Dictionary<string, object>();
        var context = new EnvironmentCallbackContext(builder.ExecutionContext, container.Resource, environment, TestContext.Current.CancellationToken);
        foreach (var callback in container.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context);
        }

        Assert.Equal("operator", environment["IntoChatOS__Auth__Username"]);
        Assert.Equal("bootstrap-secret", environment["IntoChatOS__Auth__Password"]);
        Assert.Equal("cloud", environment["IntoChatOS__Topology"]);
    }

    [Fact]
    public async Task AIHostingState_injects_integration_openai_api_key_alongside_OpenAI_ApiKey()
    {
        var builder = DistributedApplication.CreateBuilder(["--environment", "Development"]);
        var os = builder.AddIntoChatOS("os")
            .WithAI(ai => ai.Cloud(c => c.Roles(r => r.Chat(KnownModels.Gpt54Mini))));
        var kernel = builder.AddExecutable("kernel", "dotnet", ".")
            .WithReference(os);

        var envKeys = new HashSet<string>(StringComparer.Ordinal);
        var envContext = new EnvironmentCallbackContext(new DistributedApplicationExecutionContext(DistributedApplicationOperation.Run));
        foreach (var annotation in kernel.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await annotation.Callback(envContext);
        }
        foreach (var kv in envContext.EnvironmentVariables)
        {
            envKeys.Add(kv.Key);
        }

        Assert.Contains("OpenAI__ApiKey", envKeys);
        Assert.Contains("IntoChatOS__Integrations__openai__ApiKey", envKeys);
    }

    [Fact]
    public async Task LiveKitResource_WithReference_ProjectsConnectionStringAndRuntimeEnvironment_AndSkipsWhenRemoved()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        var livekit = builder.AddLiveKit("livekit", wsPort: 7880, rtcTcpPort: 7881, rtcUdpPort: 7882, apiKey: "k-test", apiSecret: "s-test");
        var kernel = builder.AddExecutable("kernel", "dotnet", ".")
            .WithReference(livekit)
            .WaitFor(livekit);

        Assert.Equal("ws://localhost:7880", livekit.Resource.PublicUrl);
        Assert.Equal(LiveKitResource.WsEndpointName, livekit.Resource.WsEndpoint.EndpointName);
        Assert.NotNull(livekit.Resource.ConnectionStringExpression);

        var env = await EvaluateEnvironmentAsync(builder, kernel.Resource);
        Assert.True(env.ContainsKey("ConnectionStrings__livekit"));
        Assert.Equal("ws://localhost:7880", env["LiveKit__ServerUrl"]);
        var internalUrl = Assert.IsType<EndpointReference>(env["LiveKit__InternalUrl"]);
        Assert.Same(livekit.Resource, internalUrl.Resource);
        Assert.Equal(LiveKitResource.WsEndpointName, internalUrl.EndpointName);
        Assert.Equal("k-test", env["LiveKit__ApiKey"]);
        Assert.Equal("s-test", env["LiveKit__ApiSecret"]);
        Assert.Equal("error,libwebrtc=off", env["RUST_LOG"]);

        // Removing the resource in run mode causes WithReference to cleanly no-op.
        builder.RemoveResources<LiveKitResource>();
        Assert.DoesNotContain(builder.Resources, static r => r is LiveKitResource);
        var afterRemoval = await EvaluateEnvironmentAsync(builder, kernel.Resource);
        Assert.DoesNotContain("ConnectionStrings__livekit", afterRemoval.Keys);
        Assert.DoesNotContain("LiveKit__ServerUrl", afterRemoval.Keys);
        Assert.DoesNotContain("LiveKit__InternalUrl", afterRemoval.Keys);
        Assert.DoesNotContain("LiveKit__ApiKey", afterRemoval.Keys);
        Assert.DoesNotContain("LiveKit__ApiSecret", afterRemoval.Keys);
    }

    [Fact]
    public async Task QdrantResource_WithReference_ProjectsEndpointHealthCheckAndConnectionString_AndSkipsWhenRemoved()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        var qdrant = builder.AddQdrant("qdrant");
        var kernel = builder.AddExecutable("kernel", "dotnet", ".")
            .WithReference(qdrant)
            .WaitFor(qdrant);

        Assert.Equal(QdrantResource.HttpEndpointName, qdrant.Resource.HttpEndpoint.EndpointName);
        Assert.NotNull(qdrant.Resource.ConnectionStringExpression);
        Assert.Contains(qdrant.Resource.Annotations.OfType<HealthCheckAnnotation>(), static h => h.Key.Contains("readyz", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(h.Key));
        Assert.NotEmpty(qdrant.Resource.Annotations.OfType<ResourceUrlsCallbackAnnotation>());

        var env = await EvaluateEnvironmentAsync(builder, kernel.Resource);
        Assert.True(env.ContainsKey("ConnectionStrings__qdrant"));
        var endpoint = Assert.IsType<EndpointReference>(env["Qdrant__Endpoint"]);
        Assert.Same(qdrant.Resource, endpoint.Resource);
        Assert.Equal(QdrantResource.HttpEndpointName, endpoint.EndpointName);

        // Removing the resource in run mode causes WithReference to cleanly no-op.
        builder.RemoveResources<QdrantResource>();
        Assert.DoesNotContain(builder.Resources, static r => r is QdrantResource);
        var afterRemoval = await EvaluateEnvironmentAsync(builder, kernel.Resource);
        Assert.DoesNotContain("ConnectionStrings__qdrant", afterRemoval.Keys);
        Assert.DoesNotContain("Qdrant__Endpoint", afterRemoval.Keys);
    }

    [Fact]
    public async Task WithIntoChatKernel_HasParityBetweenProcessAndContainerKernels()
    {
        var kernelPath = DeploymentSnapshot.ProjectPath("IntoChat.OS.Kernel");

        var processBuilder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args = ["--IntoChatOS:Topology=local", "--IntoChatOS:Shell:Enabled=false", "--IntoChatOS:Modules:sandbox:Enabled=false"],
            DisableDashboard = true,
        });
        var processOs = processBuilder.AddIntoChatOS("Modules");
        var processKernel = processBuilder.AddIntoChatKernel(
            processOs,
            kernelPath,
            options: new IntoChatKernelOptions { HomeOverride = "/custom/process-home" });

        var containerBuilder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args = ["--IntoChatOS:Topology=local", "--IntoChatOS:Shell:Enabled=false", "--IntoChatOS:Modules:sandbox:Enabled=false"],
            DisableDashboard = true,
        });
        var containerOs = containerBuilder.AddIntoChatOS("Modules");
        var containerKernel = containerBuilder.AddIntoChatKernelContainer(containerOs);

        var processEnv = await EvaluateEnvironmentAsync(processBuilder, processKernel.Resource);
        var containerEnv = await EvaluateEnvironmentAsync(containerBuilder, containerKernel.Resource);

        Assert.Equal("local", processEnv["IntoChatOS__Topology"]);
        Assert.Equal("local", containerEnv["IntoChatOS__Topology"]);
        Assert.Equal("/custom/process-home", processEnv["IntoChatOS__Home"]);
        Assert.Equal("/data/home", containerEnv["IntoChatOS__Home"]);
        Assert.Equal("false", processEnv["IntoChatOS__Modules__sandbox__Enabled"]);
        Assert.Equal("false", containerEnv["IntoChatOS__Modules__sandbox__Enabled"]);
        Assert.True(processEnv.ContainsKey("IntoChatOS__Connections__PublicOrigin"));
        Assert.True(containerEnv.ContainsKey("IntoChatOS__Connections__PublicOrigin"));
        Assert.True(processEnv.ContainsKey("Orleans__Endpoints__SiloPort"));
        Assert.Equal(RuntimeHosting.ContainerSiloPort.ToString(System.Globalization.CultureInfo.InvariantCulture), containerEnv["Orleans__Endpoints__SiloPort"]);

        Assert.Single(processKernel.Resource.Annotations.OfType<BrainSiloAnnotation>());
        Assert.Single(containerKernel.Resource.Annotations.OfType<BrainSiloAnnotation>());
        Assert.Single(processKernel.Resource.Annotations.OfType<HealthCheckAnnotation>());
        Assert.Single(containerKernel.Resource.Annotations.OfType<HealthCheckAnnotation>());
        Assert.Equal(ResourceNames.OsIcon, processKernel.Resource.Annotations.OfType<ResourceIconAnnotation>().Single().IconName);
        Assert.Equal(ResourceNames.OsIcon, containerKernel.Resource.Annotations.OfType<ResourceIconAnnotation>().Single().IconName);
    }

    [Fact]
    public void RemoveResources_ScrubsWaitAndRelationshipAnnotationsOnRemainingResources()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        var qdrant = builder.AddQdrant("qdrant");
        var livekit = builder.AddLiveKit("livekit");
        var worker = builder.AddExecutable("worker", "dotnet", ".")
            .WithReference(qdrant).WaitFor(qdrant)
            .WithReference(livekit).WaitFor(livekit)
            .WithParentRelationship(qdrant);

        Assert.Contains(worker.Resource.Annotations.OfType<WaitAnnotation>(), w => w.Resource == qdrant.Resource);
        Assert.Contains(worker.Resource.Annotations.OfType<WaitAnnotation>(), w => w.Resource == livekit.Resource);
        Assert.Contains(worker.Resource.Annotations.OfType<ResourceRelationshipAnnotation>(), r => r.Resource == qdrant.Resource);

        builder.RemoveResources<QdrantResource>();
        builder.RemoveResources<LiveKitResource>();

        Assert.DoesNotContain(builder.Resources, static r => r is QdrantResource or LiveKitResource);
        Assert.DoesNotContain(worker.Resource.Annotations.OfType<WaitAnnotation>(), w => w.Resource is QdrantResource or LiveKitResource);
        Assert.DoesNotContain(worker.Resource.Annotations.OfType<ResourceRelationshipAnnotation>(), r => r.Resource is QdrantResource or LiveKitResource);
    }

    private static async Task<Dictionary<string, object>> EvaluateEnvironmentAsync(
        IDistributedApplicationBuilder builder,
        IResource resource)
    {
        var env = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var context = new EnvironmentCallbackContext(builder.ExecutionContext, resource, env, TestContext.Current.CancellationToken);
        foreach (var callback in resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context);
        }

        return env;
    }
}
