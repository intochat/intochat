using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Software.Orleans;
using Microsoft.Software.Orleans.Contracts;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
using Xunit;

namespace Microsoft.Software.Orleans.Specs;

public sealed class OrleansSoftwareFacts
{
    [Fact]
    public void DescriptorUsesCanonicalMicrosoftOrleansId()
    {
        Assert.Equal(new SoftwareId("microsoft", "orleans"), OrleansSoftware.Descriptor.Id);
        Assert.Equal(typeof(IOrleansCluster).Assembly, OrleansSoftware.Descriptor.ContractsAssembly);
    }

    [Fact]
    public void ConfigureServicesBindsCanonicalSoftwareSection()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Software:microsoft:orleans:ClusterId"] = "test-cluster",
                ["IntoChatOS:Software:microsoft:orleans:ServiceId"] = "TestService",
                ["IntoChatOS:Software:microsoft:orleans:DashboardEnabled"] = "true",
                ["IntoChatOS:Software:microsoft:orleans:DashboardBasePath"] = "/orleans-ui",
            })
            .Build();

        var services = new ServiceCollection();
        OrleansSoftware.ConfigureServices(services, config);

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<OrleansOptions>>().Value;
        Assert.Equal("test-cluster", options.ClusterId);
        Assert.Equal("TestService", options.ServiceId);
        Assert.True(options.DashboardEnabled);
        Assert.Equal("/orleans-ui", options.DashboardBasePath);
    }

    [Fact]
    public void ValidatorRejectsEmptyClusterIdAndInvalidPorts()
    {
        var validator = new OrleansOptionsValidator();
        Assert.True(validator.Validate(null, new OrleansOptions { ClusterId = "" }).Failed);
        Assert.True(validator.Validate(null, new OrleansOptions { SiloPort = 0 }).Failed);
        Assert.True(validator.Validate(null, new OrleansOptions { GatewayPort = 70000 }).Failed);
        Assert.True(validator.Validate(null, new OrleansOptions()).Succeeded);
    }
}
