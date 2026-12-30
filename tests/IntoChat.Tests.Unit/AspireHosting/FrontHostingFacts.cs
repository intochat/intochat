using Aspire.Hosting;
using Aspire.Hosting.Yarp;
using IntoChat.Host.Configuration;

namespace IntoChat.Aspire.Hosting.Tests.Unit;

public sealed class FrontHostingFacts
{
    [Fact]
    public void FrontGatewayIsAddedWhenFrontEnabledKeyDefaultsToTrue()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args = ["--IntoChatOS:Topology=local", "--IntoChatOS:Shell:Enabled=false"],
            DisableDashboard = true,
        });

        var profile = DeploymentProfile.From(builder);
        Assert.True(profile.FrontEnabled);

        var os = builder.AddIntoChatOS("Modules");
        var kernel = builder.AddContainer("kernel", "scratch").WithHttpsEndpoint();

        var front = builder.AddIntoChatGateway(os, kernel);

        Assert.NotNull(front);
        Assert.Single(builder.Resources.OfType<YarpResource>());
    }

    [Fact]
    public void FrontGatewayIsOmittedWhenFrontEnabledKeyIsFalse()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args =
            [
                "--IntoChatOS:Topology=local",
                "--IntoChatOS:Shell:Enabled=false",
                $"--{IntoChatOSNames.FrontEnabledKey}=false",
            ],
            DisableDashboard = true,
        });

        var profile = DeploymentProfile.From(builder);
        Assert.False(profile.FrontEnabled);

        var os = builder.AddIntoChatOS("Modules");
        var kernel = builder.AddContainer("kernel", "scratch").WithHttpsEndpoint();

        var front = builder.AddIntoChatGateway(os, kernel);

        Assert.Null(front);
        Assert.Empty(builder.Resources.OfType<YarpResource>());
    }
}
