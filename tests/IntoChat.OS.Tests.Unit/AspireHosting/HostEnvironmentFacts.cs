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
            .WithAI(ai => ai.Profile(AIProfile.Cloud));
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
}
