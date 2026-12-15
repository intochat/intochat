using System.Xml.Linq;
using ArchUnitNET.Fluent;
using ArchUnitNET.xUnitV3;

namespace IntoChat.OS.Architecture.Tests.Unit;

public sealed class SovereignSecurityRatchetFacts
{
    [Fact]
    public void HostLayerNeverReferencesKernelModulesOrComponents()
    {
        var architecture = ProductionArchitecture.Graph.Value;
        var host = ProductionArchitecture.Assemblies.Single(static a => a.GetName().Name == "IntoChat.OS.Host");
        var forbidden = ProductionArchitecture.Assemblies
            .Where(static a =>
            {
                var name = a.GetName().Name!;
                return name == "IntoChat.OS.Kernel"
                    || name.StartsWith("IntoChat.OS.Kernel.", StringComparison.Ordinal)
                    || name.StartsWith("IntoChat.OS.Modules.", StringComparison.Ordinal)
                    || (name.StartsWith("IntoChat.", StringComparison.Ordinal) && !name.StartsWith("IntoChat.OS", StringComparison.Ordinal));
            })
            .ToArray();

        Assert.NotEmpty(forbidden);
        ArchRuleDefinition.Types().That().ResideInAssembly(host)
            .Should().NotDependOnAny(ArchRuleDefinition.Types().That().ResideInAssembly(forbidden[0], forbidden[1..]))
            .Because("IntoChat.OS.Host is the foundational OS host layer beneath modules, components, and IntoChat.OS.Kernel")
            .Check(architecture);
    }

    [Fact]
    public void MeshRuntimeAssemblyNeverReferencesAspireHostingOrContainerSidecars()
    {
        // The Mesh implementation is compiled into IntoChat.OS.Core; its runtime assembly (and the Core assembly that
        // carries it) must not reference Aspire hosting or the AppHost.
        var mesh = ProductionArchitecture.Assemblies.Single(static a => a.GetName().Name == "IntoChat.OS.Core");
        var referenced = mesh.GetReferencedAssemblies().Select(static r => r.Name!).ToArray();

        Assert.DoesNotContain(referenced, static r => r.StartsWith("Aspire.Hosting", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referenced, static r => r.Equals("IntoChat.OS.AppHost", StringComparison.OrdinalIgnoreCase));

        // Verify Hosting/ stays excluded from the mesh runtime types and zero third-party SaaS coordinator URLs exist in production source.
        var bannedA = "Head" + "scale";
        var bannedB = "Tail" + "scale";
        var bannedUrl = "controlplane." + "tail" + "scale.com";
        var meshTypes = mesh.GetTypes()
            .Where(static t => t.Namespace?.StartsWith("IntoChat.Mesh", StringComparison.Ordinal) == true
                || t.Namespace?.StartsWith("IntoChat.OS.Modules.Mesh", StringComparison.Ordinal) == true)
            .Select(static t => t.FullName ?? t.Name).ToArray();
        Assert.DoesNotContain(meshTypes, name => name.Contains(bannedA, StringComparison.OrdinalIgnoreCase)
            || name.Contains(bannedB, StringComparison.OrdinalIgnoreCase));

        foreach (var srcFile in Repository.SourceFiles(Repository.SourceRoot, "*.cs"))
        {
            var text = File.ReadAllText(srcFile);
            Assert.DoesNotContain(bannedUrl, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void SovereignAotPublishClosureExcludesRoslynAndMsBuildAssembliesWhenAotIsEnabled()
    {
        var kernelProjPath = Repository.ProjectNamed("IntoChat.OS.Kernel").Path;
        var doc = XDocument.Load(kernelProjPath);

        // Any MSBuild package reference on IntoChat.OS.Kernel must be build-time only (PrivateAssets=all / ExcludeAssets=runtime).
        var runtimeMsBuildRefs = doc.Descendants("PackageReference")
            .Where(static e => (e.Attribute("Include")?.Value ?? "").StartsWith("Microsoft.Build", StringComparison.Ordinal))
            .Where(static e => !string.Equals(e.Attribute("ExcludeAssets")?.Value, "runtime", StringComparison.OrdinalIgnoreCase))
            .Select(static e => e.Attribute("Include")!.Value)
            .ToArray();
        Assert.Empty(runtimeMsBuildRefs);

        // When IntoChatOSAot property group or condition is evaluated on IntoChat.OS.Kernel.csproj, verify no unconditional
        // Microsoft.CodeAnalysis.* PackageReference exists on IntoChat.OS.Kernel.
        var directCodeAnalysisRefs = doc.Descendants("PackageReference")
            .Where(static e => (e.Attribute("Include")?.Value ?? "").StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal))
            .Select(static e => e.Attribute("Include")!.Value)
            .ToArray();
        Assert.Empty(directCodeAnalysisRefs);
    }

    [Fact]
    public void AllComponentAndComponentContractAssembliesAreAuditedByProductionArchitecture()
    {
        var loaded = ProductionArchitecture.Assemblies.Select(static a => a.GetName().Name!).ToHashSet(StringComparer.Ordinal);
        foreach (var component in Repository.ComponentNames())
        {
            var implCsproj = Path.Combine(Repository.ComponentsRoot, component, $"IntoChat.{component}.csproj");
            if (File.Exists(implCsproj))
            {
                Assert.Contains($"IntoChat.{component}", loaded);
            }

            var contractsCsproj = Path.Combine(Repository.ComponentsRoot, component, "Contracts", $"IntoChat.{component}.Contracts.csproj");
            if (File.Exists(contractsCsproj))
            {
                Assert.Contains($"IntoChat.{component}.Contracts", loaded);
            }
        }
    }

    private static readonly HashSet<string> AllowedModulePlatformAdapterFiles = new(StringComparer.Ordinal)
    {
        "src/Modules/AI/Contracts/Devices/Routing/IConnectedComputeRouter.cs",
        "src/Modules/AI/Devices/DevicesModule.cs",
        "src/Modules/AI/Devices/DevicesOptions.cs",
        "src/Modules/AI/Devices/Link/DeviceCredentials.cs",
        "src/Modules/AI/Devices/Link/LocalPcResourceExecutor.cs",
        "src/Modules/AI/Devices/Runtimes/LlamaCpp/LlamaCppModels.cs",
        "src/Modules/AI/Devices/Runtimes/LlamaCpp/LlamaCppRuntime.cs",
        "src/Modules/Identity/Accounts/AccountSession.cs",
        "src/Modules/Identity/Accounts/PresenceProofValidator.cs",
        "src/Modules/Infrastructure/Storage/ConfinedDiskCoordinator.cs",
        "src/Modules/Infrastructure/Storage/ConfinedDiskStorage.cs",
        "src/Modules/Infrastructure/Storage/ConfinedRemovableMediaMounter.cs",
        "src/Modules/Infrastructure/Storage/LocalDiskNeuron.cs",
        "src/Modules/Infrastructure/Storage/LocalVolumes.cs",
        "src/Modules/Infrastructure/Windows/LocalWindowsDeviceBootstrap.cs",
        "src/Modules/Infrastructure/Windows/WindowsEndpoints.cs",
        "src/Modules/Infrastructure/Windows/WindowsNeuron.cs",
        "src/Modules/Plugins/GitHub/WorkTree/GitCommandRunner.cs",
        "src/Modules/Plugins/GitHub/WorkTree/SandboxVolumeHost.cs",
        "src/Modules/Plugins/GitHub/WorkTree/WorkTreeGitInspector.cs",
        "src/Modules/Plugins/Webhooks/CloudflaredBinary.cs",
        "src/Modules/Workspace/DevBox/DevBoxWorkspaceCore.cs",
    };

    [Fact]
    public void DomainModulesDoNotIntroduceNewOperatingSystemBranchesAndCorePortsResideInFrameworkAndHost()
    {
        Assert.Equal("DigitalBrain", typeof(DigitalBrain.State.IBrainStateStore).Assembly.GetName().Name);
        Assert.Equal("DigitalBrain", typeof(DigitalBrain.State.IBrainGraphStore).Assembly.GetName().Name);
        Assert.Equal("DigitalBrain", typeof(DigitalBrain.State.IBrainVectorStore).Assembly.GetName().Name);
        Assert.Equal("DigitalBrain", typeof(DigitalBrain.State.IBrainCasStore).Assembly.GetName().Name);
        Assert.Equal("DigitalBrain", typeof(DigitalBrain.Hosting.IDigitalBrainBuilder).Assembly.GetName().Name);
        Assert.Equal("IntoChat.OS.Host", typeof(IntoChat.OS.Host.Strategies.EnvironmentProfile).Assembly.GetName().Name);

        var offenders = new List<string>();
        foreach (var file in Repository.SourceFiles(Repository.ModulesRoot, "*.cs"))
        {
            var rel = Repository.Relative(file);
            var text = File.ReadAllText(file);
            var hasOsBranch = text.Contains("OperatingSystem.IsWindows(", StringComparison.Ordinal)
                || text.Contains("OperatingSystem.IsLinux(", StringComparison.Ordinal)
                || text.Contains("OperatingSystem.IsMacOS(", StringComparison.Ordinal)
                || text.Contains("OperatingSystem.IsAndroid(", StringComparison.Ordinal)
                || text.Contains("OperatingSystem.IsIOS(", StringComparison.Ordinal);
            if (hasOsBranch && !AllowedModulePlatformAdapterFiles.Contains(rel))
            {
                offenders.Add(rel);
            }
        }

        Assert.True(
            offenders.Count == 0,
            "New OperatingSystem.Is* branch introduced inside src/Modules (use IntoChat.OS.Host.Strategies ports instead):\n"
            + string.Join('\n', offenders));
    }
}
