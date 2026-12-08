using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Aspire.Hosting.Tests.Unit;

public sealed class ResourceNameFacts
{
    // Aspire's own internal resource names start with a double underscore; every other resource is covered by the naming rule.
    private static readonly string[] NotYetRenamed = ["_" + "_"];

    private static IntoChatOSBuilder ComposeWithAutoOllama(string topology)
        => topology == "local"
            ? AppHostChainFacts.Compose(
                topology,
                ("IntoChatOS:Ollama:AutoContainer", "true"),
                ("IntoChatOS:Modules:devices:Options:Ollama:Endpoint", "http://127.0.0.1:1"))
            : AppHostChainFacts.Compose(topology);

    private static string[] OwnedNames(IntoChatOSBuilder os)
        => [.. os.ApplicationBuilder.Resources
            .Select(static r => r.Name)
            .Where(name => !NotYetRenamed.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal)];

    [Fact]
    public void RunModePublishModeFlutterTargetsSwitchesAndMultiBrainResourceNamesHold()
    {
        string[] expectedLocal =
        [
            "intochat", "ai", "aspire", "mcp", "mesh", "orleans", "sandbox", "web",
            "sandbox-worker", "os", "os-gateway", "os-rebuilder", "openai-api-key", "Modules-intochat-os-master-key",
        ];
        Assert.Equal(string.Join(", ", expectedLocal.Order(StringComparer.Ordinal)), string.Join(", ", OwnedNames(ComposeWithAutoOllama("local"))));

        var local = AppHostChainFacts.Compose("local");
        var localNames = local.ApplicationBuilder.Resources.Select(static r => r.Name).ToArray();
        Assert.Contains("os", localNames);
        Assert.Contains("os-gateway", localNames);
        Assert.Equal(("Modules", "os"), (local.Name, local.ServiceId));

        var cloud = AppHostChainFacts.Compose("cloud");
        Assert.Equal("os", cloud.ServiceId);
        Assert.Contains("Modules-grainstate", cloud.ApplicationBuilder.Resources.Select(static r => r.Name));

        foreach (var topology in new[] { "local", "cloud" })
        {
            var resources = ComposeWithAutoOllama(topology).ApplicationBuilder.Resources;
            foreach (var node in resources.OfType<IntoChatOSModuleResource>())
            {
                Assert.Equal("intochat", ParentOf(node)?.Name);
            }
            if (topology == "local") { Assert.Equal("sandbox", ParentOf(Named(resources, "sandbox-worker"))?.Name); }
        }

        // Flutter targets & switches
        var shellRes = ComposeWithShell().ApplicationBuilder.Resources;
        foreach (var child in new[] { "flutter-windows", "flutter-linux", "flutter-macos", "flutter-android", "flutter-ios", "flutter-web" })
        {
            Assert.Equal("flutter", ParentOf(Named(shellRes, child))?.Name);
        }
        var webRes = ComposeWithShell(("IntoChatOS:Modules:flutter:Options:Hosting:Kind", "Web")).ApplicationBuilder.Resources;
        Assert.Equal("flutter", ParentOf(Named(webRes, "flutter-web"))?.Name);

        foreach (var (moduleId, shown, child, switchKey) in new[]
        {
            ("flutter", "flutter", (string?)"flutter-windows", "IntoChatOS:Shell:Enabled"),
            ("webtools", "web", null, "IntoChatOS:Modules:webtools:Enabled"),
        })
        {
            var on = ComposeWithShell((switchKey, "true"));
            Assert.Contains(moduleId, on.Modules);
            if (child is not null) { Assert.Contains(child, on.ApplicationBuilder.Resources.Select(static r => r.Name)); }
            var off = ComposeWithShell((switchKey, "false"));
            Assert.DoesNotContain(moduleId, off.Modules);
            Assert.DoesNotContain(off.ApplicationBuilder.Resources, r => r.Name == shown || r.Name.StartsWith(shown + "-", StringComparison.Ordinal));
        }

        // Publish mode
        var pubOs = ComposeForPublish();
        Assert.True(pubOs.ApplicationBuilder.ExecutionContext.IsPublishMode);
        string[] expectedPub =
        [
            "Modules", "Modules-ai", "Modules-aspire", "Modules-github", "Modules-intochat-os-master-key",
            "Modules-flutter", "FlutterShell", "Modules-mcp", "Modules-mesh", "Modules-orleans", "Modules-sandbox",
            "Modules-searxng", "Modules-searxng-secret", "Modules-webtools", "sandbox", "OperatingSystem-a", "OperatingSystem-front",
        ];
        Assert.Equal(string.Join(", ", expectedPub.Order(StringComparer.Ordinal)), string.Join(", ", OwnedNames(pubOs)));

        // Two-brain run and publish
        var (twoOs, twoCloud) = ComposeTwoBrains();
        Assert.Equal(("intochat", "Cloud"), (twoOs.Resource.Resource.Name, twoCloud.Resource.Resource.Name));
        Assert.Equal(Path.Combine(twoCloud.Profile!.Home, "Cloud"), OperatingSystemHosting.KernelHome(twoCloud, twoCloud.Profile));

        var (twoPubOs, twoPubCloud) = ComposeTwoBrains("--operation", "publish", "--output-path", Path.Combine(Path.GetTempPath(), "intochat-two-brain-publish"));
        Assert.Equal(string.Join(", ", TwoBrainPublishNames.Order(StringComparer.Ordinal)), string.Join(", ", OwnedNames(twoPubOs)));
        Assert.Equal(twoPubCloud.Profile!.Home, OperatingSystemHosting.KernelHome(twoPubCloud, twoPubCloud.Profile));

        var instBuilder = DistributedApplication.CreateBuilder([]);
        Assert.Equal(["os"], ResourceNames.OsInstances(instBuilder, ["a"]));
        Assert.Equal(["os-a", "os-b"], ResourceNames.OsInstances(instBuilder, ["a", "b"]));
    }

    private static IntoChatOSBuilder ComposeWithShell(params (string Key, string Value)[] settings)
        => AppHostChainFacts.Compose("local", [("IntoChatOS:Shell:Enabled", "true"), .. settings]);

    private static IResource Named(IEnumerable<IResource> resources, string name) => Assert.Single(resources, r => r.Name == name);

    private static IResource? ParentOf(IResource resource)
        => resource.Annotations.OfType<ResourceRelationshipAnnotation>().SingleOrDefault(static a => a.Type == "Parent")?.Resource;

    private static IntoChatOSBuilder ComposeForPublish()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args = ["--operation", "publish", "--output-path", Path.Combine(Path.GetTempPath(), "intochat-names-publish"), "--IntoChatOS:Topology=local", "--IntoChatOS:Shell:Enabled=true"],
            DisableDashboard = true,
        });
        var os = builder.AddIntoChatOS("Modules")
            .WithAI(ai => ai.Web(w => w.SearXng()))
            .WithModule<IntoChat.OS.Modules.Microsoft.GitHub.GitHubModule>()
            .WithInfrastructure(infra => infra.Sandbox(ResourceBacking.LocalContainer));
        var kernel = builder.AddIntoChatKernel(os, DeploymentSnapshot.ProjectPath("IntoChat.OS.Kernel"));
        builder.AddIntoChatGateway(os, kernel);
        return os.Resource.Composition;
    }

    private static readonly string[] TwoBrainPublishNames =
    [
        "Modules", "Modules-ai", "Modules-aspire", "Modules-flutter", "Modules-intochat-os-master-key", "Modules-mcp", "Modules-mesh",
        "Modules-orleans", "Modules-sandbox", "Modules-searxng", "Modules-searxng-secret", "Modules-webtools",
        "FlutterShell", "sandbox", "OperatingSystem-container",
        "Cloud", "Cloud-aspire", "Cloud-intochat-os-master-key", "Cloud-mesh", "Cloud-orleans",
        "OperatingSystem-a", "OperatingSystem-front",
    ];

    private static (IntoChatOSBuilder Os, IntoChatOSBuilder Cloud) ComposeTwoBrains(params string[] args)
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args = ["--IntoChatOS:Shell:Enabled=true", "--IntoChatOS:Ollama:AutoContainer=false", .. args],
            DisableDashboard = true,
        });
        var os = builder.AddIntoChatOS("Modules")
            .WithAI(ai => ai.Web(w => w.SearXng()))
            .WithInfrastructure(infra => infra.Sandbox(ResourceBacking.LocalContainer));
        builder.AddIntoChatKernelContainer(os);
        var hosting = IntoChatOSHostingOptions.Named(builder.Configuration, "os");
        var cloud = builder.AddIntoChatOS("Cloud", hosting with { ServiceId = hosting.ServiceId + "-cloud" });
        var cloudKernel = builder.AddIntoChatKernel(cloud, DeploymentSnapshot.ProjectPath("IntoChat.OS.Kernel"));
        builder.AddIntoChatGateway(cloud, cloudKernel);
        return (os.Resource.Composition, cloud.Resource.Composition);
    }
}
