using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace IntoChat.OS.Aspire.Hosting.Tests.Unit;

public sealed class ResourceIconFacts
{
    [Fact]
    public void EachModuleIdHasItsIcon()
    {
        (string ModuleId, string Icon)[] expected =
        [
            ("ai", "BrainCircuit"), ("aspire", "Pulse"), ("devices", "Phone"), ("github", "BranchFork"),
            ("mcp", "PlugConnected"), ("orleans", "Organization"), ("sandbox", "Box"), ("flutter", "Desktop"),
            ("webtools", "Globe"), ("postgres", "Database"), ("clickhouse", "Database"),
            ("playwright", "WindowDevTools"), ("artcraft", "Color"), ("something-new", "Apps"),
        ];
        foreach (var (moduleId, icon) in expected)
        {
            Assert.Equal(icon, ResourceNames.Icon(moduleId));
        }
    }

    [Fact]
    public void EveryComponentNodeTheRootAndTheKernelHaveAnIcon()
    {
        var os = ComposeWithShell();
        var resources = os.ApplicationBuilder.Resources;

        var nodes = resources.OfType<IntoChatOSModuleResource>().ToArray();
        Assert.NotEmpty(nodes);
        foreach (var moduleId in os.Modules)
        {
            var node = Assert.Single(nodes, n => n.Name == ResourceNames.Shown(moduleId));
            Assert.Equal(ResourceNames.Icon(moduleId), IconOf(node));
        }

        Assert.Equal("Home", IconOf(Assert.Single(resources.OfType<IntoChatOSResource>())));
        Assert.Equal("Server", IconOf(Assert.Single(resources, r => r.Name == ResourceNames.Os)));
        Assert.Equal("ArrowRouting", IconOf(Assert.Single(resources, r => r.Name == ResourceNames.OsGateway)));
    }

    [Fact]
    public void PublishModeAlsoCarriesTheIcons()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args = ["--operation", "publish", "--output-path", Path.Combine(Path.GetTempPath(), "intochat-icons-publish"), "--IntoChatOS:Topology=local"],
            DisableDashboard = true,
        });
        var os = builder.AddIntoChatOS("Modules").WithModule<IntoChat.OS.Modules.Microsoft.GitHub.GitHubModule>();
        var kernel = builder.AddIntoChatKernel(os, DeploymentSnapshot.ProjectPath("IntoChat.OS.Kernel"));
        builder.AddIntoChatGateway(os, kernel);
        var resources = builder.Resources;

        Assert.Equal("Home", IconOf(Assert.Single(resources.OfType<IntoChatOSResource>())));
        Assert.Equal("Server", IconOf(Assert.Single(resources, r => r.Name == "OperatingSystem-a")));
        Assert.Equal("ArrowRouting", IconOf(Assert.Single(resources, r => r.Name == "OperatingSystem-front")));
        Assert.Equal("BranchFork", IconOf(Assert.Single(resources.OfType<IntoChatOSModuleResource>(), n => n.Name == "Modules-github")));
    }

    private static IntoChatOSBuilder ComposeWithShell()
        => AppHostChainFacts.Compose("local", [("IntoChatOS:Shell:Enabled", "true")]);

    private static string? IconOf(IResource resource)
        => resource.Annotations.OfType<ResourceIconAnnotation>().SingleOrDefault()?.IconName;
}
