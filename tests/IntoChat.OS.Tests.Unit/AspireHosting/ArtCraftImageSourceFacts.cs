using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.ArtCraft.Aspire.Hosting;

namespace IntoChat.OS.Aspire.Hosting.Tests.Unit;

// ArtCraft hosts a single unified MCP suite container (os-artcraft-mcp) mounting /workspaces; WASM web UIs are served by the OS Kernel itself.
public sealed class ArtCraftImageSourceFacts
{
    private static IDistributedApplicationBuilder Compose(string? registry, bool explicitStart = false)
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        builder.AddIntoChatOSBrain("modules", new IntoChatOSHostingOptions())
            .WithHosting<ArtCraftModuleHosting, ArtCraftModuleOptions>(o =>
            {
                o.WithHostedApps();
                o.ImageRegistry = registry;
                o.ExplicitStartAll = explicitStart;
            });
        return builder;
    }

    private static IResource SuiteContainer(IDistributedApplicationBuilder builder) =>
        Assert.Single(builder.Resources.OfType<ContainerResource>(), r => r.Name.EndsWith("artcraft-mcp", StringComparison.Ordinal));

    [Fact]
    public void AConfiguredRegistryRunsSingleUnifiedSuiteImageWithoutDockerfileBuildOrWebContainers()
    {
        var builder = Compose("ghcr.io/intochat");
        var mcp = SuiteContainer(builder);

        var image = Assert.Single(mcp.Annotations.OfType<ContainerImageAnnotation>());
        Assert.Equal("ghcr.io/intochat/os-artcraft-mcp", image.Image);
        Assert.Equal(ArtCraftModuleHosting.DefaultTag, image.Tag);
        Assert.Empty(mcp.Annotations.OfType<DockerfileBuildAnnotation>());
        Assert.DoesNotContain(builder.Resources, r => r.Name.EndsWith("-web", StringComparison.Ordinal));
        Assert.Single(builder.Resources.OfType<ContainerResource>());
    }

    [Fact]
    public void WithoutARegistryTheUnifiedMcpDockerfileIsBuiltLocally()
    {
        var builder = Compose(null);
        var mcp = SuiteContainer(builder);

        Assert.Single(mcp.Annotations.OfType<DockerfileBuildAnnotation>());
        Assert.Single(builder.Resources.OfType<ContainerResource>());
    }

    [Fact]
    public void SuiteContainerMountsWorkspacesRootAndHonorsExplicitStart()
    {
        var builder = Compose("ghcr.io/intochat", explicitStart: true);
        var mcp = SuiteContainer(builder);

        Assert.Contains(mcp.Annotations.OfType<ContainerMountAnnotation>(), m => m.Target == ArtCraftWorkspaceMount.DefaultMountRoot);
        Assert.Single(mcp.Annotations.OfType<ExplicitStartupAnnotation>());
    }

    [Fact]
    public void OptionsResolveNamedServerMcpEndpointsForAll15UpstreamStudiosAndExcludeHubAndSolidCraft()
    {
        var options = new ArtCraftModuleOptions { BaseUrl = "http://intochat-prod-artcraft-mcp:8000/" };

        var upstream = ArtCraftCatalog.All.Where(static d => d.HasUpstreamMcp).ToArray();
        Assert.Equal(15, upstream.Length);
        foreach (var descriptor in upstream)
        {
            Assert.Equal(
                $"http://intochat-prod-artcraft-mcp:8000/servers/{descriptor.Id}/mcp",
                options.ResolveMcpUrl(descriptor.Studio));
        }

        Assert.Null(options.GetMcp(ArtCraftCatalog.HubId));
        Assert.Null(options.GetMcp("solidcraft"));
    }
}
