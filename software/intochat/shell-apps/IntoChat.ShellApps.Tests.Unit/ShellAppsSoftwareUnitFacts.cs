using DigitalBrain;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Settings;
using IntoChat.ShellApps;
using IntoChat.Software;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.ShellApps.Tests.Unit;

public sealed class ShellAppsSoftwareUnitFacts
{
    [Fact]
    public void ShellAppsAssemblyHasZeroForbiddenCoupling()
    {
        var referencedAssemblies = typeof(ShellAppsSoftware).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(referencedAssemblies, static a =>
            a.Name is not null && (
                a.Name.Contains("IntoChat.OS", StringComparison.OrdinalIgnoreCase) ||
                a.Name.Contains("IntoChat.Software", StringComparison.OrdinalIgnoreCase) ||
                a.Name.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) ||
                a.Name.Contains("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase) ||
                a.Name.Contains("Microsoft.Extensions.AI", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void ShellAppsDualOptionsBindingPrefersPrimaryOverLegacy()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["IntoChatOS:Modules:apps:Options:MaxMountedBehaviors"] = "16",
                ["IntoChatOS:Modules:apps:Options:DefaultGalleryPageSize"] = "40",
                ["IntoChatOS:Software:intochat:shell-apps:MaxMountedBehaviors"] = "48",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSoftware<ShellAppsSoftware, ShellAppsOptions, ShellAppsOptionsValidator>(config);

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<ShellAppsOptions>>().Value;
        Assert.Equal(48, options.MaxMountedBehaviors);
        Assert.Equal(40, options.DefaultGalleryPageSize);
    }

    [Fact]
    public async Task ShellAppsBootsInMemoryHarnessAndExposesSettingsAndRegistry()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<ShellAppsSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        Assert.Equal(SoftwareRuntimeMode.InMemory, harness.Mode);
        Assert.Equal(new SoftwareId("intochat", "shell-apps"), ShellAppsSoftware.Descriptor.Id);
        Assert.Equal(typeof(IBehaviorHost).Assembly, ShellAppsSoftware.Descriptor.ContractsAssembly);

        var registry = harness.Services.GetRequiredService<IShellAppRegistry>();
        var apps = registry.GetApps();
        Assert.Equal(5, apps.Count);
        Assert.NotNull(registry.Find("marketplace"));
        Assert.NotNull(registry.Find("browser"));
        Assert.NotNull(registry.Find("gallery"));
        Assert.NotNull(registry.Find("calls"));
        Assert.NotNull(registry.Find("settings"));

        var contributors = harness.Services.GetServices<ISettingsContributor>().ToArray();
        var contributor = Assert.Single(contributors);
        var schema = contributor.DescribeSettings();
        Assert.Equal(ShellAppsSoftware.PackageId, schema.Owner);
        Assert.Equal("Shell Apps", schema.SectionTitle);
        Assert.Equal(4, schema.Fields.Count);
    }

    [Fact]
    public async Task BehaviorGrantPortTracksAndRevokesScopedContracts()
    {
        var ct = TestContext.Current.CancellationToken;
        var grants = new InMemoryBehaviorGrantPort();
        var brainId = new BrainId("alice");

        await grants.GrantAsync(brainId, "calc-script", ["chat.shelf", "behavior.topology"], ct);
        Assert.Equal(["chat.shelf", "behavior.topology"], grants.GetGrantedContracts(brainId, "calc-script"));

        await grants.RevokeAsync(brainId, "calc-script", ct);
        Assert.Empty(grants.GetGrantedContracts(brainId, "calc-script"));
    }
}
