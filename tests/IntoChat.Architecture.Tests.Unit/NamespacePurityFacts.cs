using IntoChat.Host.Custody;
using System.Reflection;
using System.Text.RegularExpressions;
using IntoChat.Neurons;
using IntoChat.Software;

namespace IntoChat.Architecture.Tests.Unit;

public sealed partial class NamespacePurityFacts
{
    private const string SolutionFile = "IntoChat.slnx";

    private static readonly string[] EvictedDumpDirectories =
    [
        Path.Combine("src", "Modules"),
        Path.Combine("src", "IntoChat.Contracts"),
        Path.Combine("src", "IntoChat.UI"),
        Path.Combine("src", "IntoChat.Generators"),
        Path.Combine("src", "IntoChat.Client"),
        Path.Combine("src", "IntoChat.Host"),
        Path.Combine("src", "IntoChat.Kernel"),
        Path.Combine("src", "IntoChat.Sandbox"),
        Path.Combine("src", "IntoChat.SkillVerifier"),
        Path.Combine("src", "IntoChat.Release"),
        Path.Combine("src", "IntoChat.AppHost"),
        Path.Combine("src", "Features"),
        Path.Combine("src", "Contexts"),
        Path.Combine("src", "Components"),
        Path.Combine("sdk", "IntoChat.Auth.Wire"),
        Path.Combine("sdk", "IntoChat.Sdk.Wire"),
        Path.Combine("sdk", "IntoChat.UI"),
        Path.Combine("sdk", "IntoChat", "Behaviors"),
        Path.Combine("sdk", "IntoChat", "Capabilities", "Secrets"),
        Path.Combine("sdk", "IntoChat", "Capabilities", "Settings"),
        Path.Combine("sdk", "IntoChat", "Capabilities", "Identity"),
        Path.Combine("sdk", "IntoChat", "Secrets"),
        Path.Combine("sdk", "IntoChat", "Connections"),
        Path.Combine("sdk", "IntoChat", "Http"),
        Path.Combine("sdk", "IntoChat", "Settings"),
        Path.Combine("sdk", "IntoChat", "Grains"),
        Path.Combine("sdk", "IntoChat", "Storage"),
        Path.Combine("sdk", "IntoChat", "Mesh"),
        Path.Combine("sdk", "IntoChat", "Sandbox"),
        Path.Combine("sdk", "IntoChat", "Synapses", "Asks"),
        Path.Combine("sdk", "IntoChat", "Synapses", "Host"),
        Path.Combine("sdk", "IntoChat", "Synapses", "Install"),
        Path.Combine("sdk", "IntoChat", "Capabilities", "AI"),
        Path.Combine("sdk", "IntoChat", "Capabilities", "Tools"),
        Path.Combine("sdk", "IntoChat", "Capabilities", "Workspace"),
        Path.Combine("sdk", "IntoChat", "Capabilities", "Devices"),
        Path.Combine("sdk", "IntoChat", "Capabilities", "Sandbox"),
        Path.Combine("sdk", "IntoChat", "Primitives", "Cryptography"),
        Path.Combine("sdk", "IntoChat", "Primitives", "Caching"),
        Path.Combine("sdk", "IntoChat", "Primitives", "Time"),
        Path.Combine("sdk", "IntoChat", "Primitives", "State"),
        Path.Combine("sdk", "IntoChat", "Confirmation"),
        Path.Combine("sdk", "IntoChat", "Observation"),
        Path.Combine("sdk", "IntoChat", "Operations"),
        Path.Combine("sdk", "IntoChat", "Synapses"),
        Path.Combine("sdk", "IntoChat", "Signals", "Watch"),
        Path.Combine("software", "intochat", "shell"),
        Path.Combine("software", "intochat", "roslyn-compiler"),
        Path.Combine("src", "IntoChat.Worker"),
        Path.Combine("src", "IntoChat.Custody"),
        Path.Combine("src", "IntoChat.Provisioning"),
        Path.Combine("src", "IntoChat.Persistence"),
        Path.Combine("src", "IntoChat.BrainHost"),
        Path.Combine("src", "IntoChat.Runtime"),
        Path.Combine("src", "IntoChat.Aspire"),
        Path.Combine("tools", "IntoChat.Aspire", "AppHost", "Deployment"),
        Path.Combine("tools", "IntoChat.Aspire", "Release"),
        Path.Combine("tools", "IntoChat.Aspire", "AppHost", "Hosting", "Modules", "ArtCraft"),
        Path.Combine("tools", "IntoChat.Aspire", "AppHost", "Hosting", "Modules", "CiRunners"),
        Path.Combine("tools", "IntoChat.Aspire", "AppHost", "Hosting", "Modules", "DevContainers"),
        Path.Combine("tools", "IntoChat.Aspire", "AppHost", "Hosting", "Modules", "Secrets"),
        Path.Combine("tools", "IntoChat.Aspire", "AppHost", "Hosting", "Modules", "Web"),
        Path.Combine("sdk", "IntoChat", "ModuleContracts"),
        Path.Combine("sdk", "IntoChat", "Chat"),
        Path.Combine("sdk", "IntoChat", "Memory"),
        Path.Combine("os", "IntoChat.OS", "Provisioning", "Browser"),
        Path.Combine("os", "IntoChat.OS", "Provisioning", "CiRunners"),
        Path.Combine("os", "IntoChat.OS", "Provisioning", "Mcp", "Passenger"),
        Path.Combine("ui", "halium"),
    ];

    [GeneratedRegex(@"^\s*namespace\s+DigitalBrain(\b|\.)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex DigitalBrainNamespaceDeclarationRegex();

    [GeneratedRegex(@"^\s*namespace\s+IntoChat\.OS(\b|\.)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex LegacyIntoChatOsNamespaceDeclarationRegex();

    [GeneratedRegex(@"^\s*namespace\s+IntoChat\.Modules\.Flutter(\b|\.)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex LegacyFlutterNamespaceDeclarationRegex();

    [Fact]
    public void NoSourceOrTestFileOutsideFrameworkDeclaresDigitalBrainOrLegacyIntoChatOsOrFlutterNamespace()
    {
        var root = FindRepoRoot();
        var violations = new[] { "sdk", "software", "tools", "tests" }
            .SelectMany(folder => FindForbiddenNamespaceDeclarations(root, Path.Combine(root, folder)))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Files declaring a forbidden DigitalBrain, legacy IntoChat.OS, or IntoChat.Modules.Flutter namespace:\n" + string.Join('\n', violations));
    }

    private static IEnumerable<string> FindForbiddenNamespaceDeclarations(string root, string folderPath)
    {
        if (!Directory.Exists(folderPath)) { yield break; }

        foreach (var file in Directory.EnumerateFiles(folderPath, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildArtifact(file)) { continue; }
            var content = File.ReadAllText(file);
            if (DigitalBrainNamespaceDeclarationRegex().IsMatch(content)
                || LegacyIntoChatOsNamespaceDeclarationRegex().IsMatch(content)
                || LegacyFlutterNamespaceDeclarationRegex().IsMatch(content))
            {
                yield return Path.GetRelativePath(root, file);
            }
        }
    }

    [Fact]
    public void NoProductionAssemblyDefinesTypesInDigitalBrainOrLegacyIntoChatOsNamespace()
    {
        var violations = new List<string>();
        foreach (var type in ProductionArchitecture.Types)
        {
            var assemblyName = type.Assembly.GetName().Name;
            if (assemblyName is not null && (assemblyName.StartsWith("DigitalBrain", StringComparison.Ordinal) || assemblyName == "IntoChat.OS")) { continue; }
            if (string.Equals(type.Namespace, "DigitalBrain", StringComparison.Ordinal)
                || type.Namespace?.StartsWith("DigitalBrain.", StringComparison.Ordinal) == true
                || string.Equals(type.Namespace, "IntoChat.OS", StringComparison.Ordinal)
                || type.Namespace?.StartsWith("IntoChat.OS.", StringComparison.Ordinal) == true
                || string.Equals(type.Namespace, "IntoChat.Modules.Flutter", StringComparison.Ordinal)
                || type.Namespace?.StartsWith("IntoChat.Modules.Flutter.", StringComparison.Ordinal) == true)
            {
                violations.Add($"{assemblyName}: {type.FullName}");
            }
        }

        Assert.True(violations.Count == 0, "Forbidden namespace types:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void SdkAssemblyContainsZeroNeuronImplementations()
    {
        var sdkAssembly = typeof(ISoftware).Assembly;
        var neuronTypes = sdkAssembly.GetTypes()
            .Where(static t => t is { IsClass: true, IsAbstract: false } && t.IsDefined(typeof(NeuronAttribute), inherit: false))
            .Select(static t => t.FullName ?? t.Name)
            .ToList();

        Assert.True(neuronTypes.Count == 0, "sdk/IntoChat must declare 0 [Neuron] implementations:\n" + string.Join('\n', neuronTypes));

        var aliasedContracts = sdkAssembly.GetTypes()
            .Where(static t => t.IsInterface && t.IsDefined(typeof(IntoChat.Contracts.NeuronAliasAttribute), inherit: false))
            .Select(static t => t.FullName ?? t.Name)
            .ToList();

        Assert.True(aliasedContracts.Count == 0, "sdk/IntoChat must declare 0 [NeuronAlias] contracts:\n" + string.Join('\n', aliasedContracts));
    }

    [Fact]
    public void CustodyRingZeroAssemblyNeverReferencesHigherRingsOrSqliteOrPostgres()
    {
        var custodyAssembly = typeof(IMasterKeyCustody).Assembly;
        var referenced = custodyAssembly.GetReferencedAssemblies()
            .Select(static r => r.Name ?? string.Empty)
            .ToList();

        string[] forbidden =
        [
            "IntoChat.Persistence",
            "IntoChat.Provisioning",
            "IntoChat.BrainHost",
            "IntoChat.Runtime",
            "IntoChat.Software",
            "IntoChat.Worker",
            "IntoChat.Aspire",
            "Microsoft.Data.Sqlite",
            "Npgsql",
            "Ambystech.Relate",
            "Microsoft.Playwright",
            "Microsoft.CodeAnalysis",
        ];

        foreach (var bad in forbidden)
        {
            Assert.DoesNotContain(referenced, r => string.Equals(bad, "Microsoft.Extensions.AI", StringComparison.OrdinalIgnoreCase)
                ? string.Equals(r, bad, StringComparison.OrdinalIgnoreCase)
                : r.StartsWith(bad, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void SdkAssemblyContainsZeroIModuleOrLocalRunDefaults()
    {
        var sdkAssembly = typeof(ISoftware).Assembly;
        Assert.Null(sdkAssembly.GetType("IntoChat.Modules.IModule"));
        Assert.Null(sdkAssembly.GetType("IntoChat.Modules.ModuleDescriptor"));
        Assert.Null(sdkAssembly.GetType("IntoChat.Modules.ModuleAttribute"));
        Assert.Null(typeof(IMasterKeyCustody).Assembly.GetType("IntoChat.Host.Configuration.LocalRunDefaults"));

        string[] retiredBundleAndAppTypes =
        [
            "IntoChat.Modules.Apps.ExperienceBundle",
            "IntoChat.Modules.Apps.ExperienceManifest",
            "IntoChat.Modules.Apps.IExperienceStore",
            "IntoChat.Modules.Apps.SkillPackagerNeuron",
            "IntoChat.Modules.Apps.ISkillPackager",
            "IntoChat.Modules.Apps.CompiledApps",
            "IntoChat.Modules.Apps.ICompiledApps",
            "IntoChat.Modules.Apps.ShippedApps",
            "IntoChat.Modules.Apps.AppBundle",
            "IntoChat.Modules.Apps.AppManifest",
            "IntoChat.Modules.Apps.SkillBundle",
            "IntoChat.Modules.Apps.SkillManifest",
            "IntoChat.Modules.ArtCraft.Aspire.Hosting.ArtCraftModuleHosting",
            "IntoChat.Modules.Web.Aspire.Hosting.WebModuleHosting",
            "IntoChat.CiRunners.Hosting.CiRunnerModuleHosting",
            "IntoChat.AppHost.Hosting.Modules.Secrets.SecretsHostingExtensions",
            "IntoChat.Aspire.Hosting.ShellDevHosting",
        ];

        foreach (var retired in retiredBundleAndAppTypes)
        {
            Assert.DoesNotContain(ProductionArchitecture.Types, t => string.Equals(t.FullName, retired, StringComparison.Ordinal));
        }

        var softwareTypes = ProductionArchitecture.Types
            .Where(static t => t is { IsClass: true, IsAbstract: false } && typeof(ISoftware).IsAssignableFrom(t))
            .ToList();
        Assert.NotEmpty(IntoChat.Kernel.RuntimeModules.All);
        foreach (var descriptor in IntoChat.Kernel.RuntimeModules.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Id.Owner));
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Id.Name));
        }
    }

    [Fact]
    public void PureIntoChatOsSupervisorHasZeroDatabaseAiOrChatImplementationDependencies()
    {
        var osAssembly = typeof(IntoChat.OS.Supervisor.OperatingSystemHost).Assembly;
        var referenced = osAssembly.GetReferencedAssemblies()
            .Select(static r => r.Name ?? string.Empty)
            .ToList();

        string[] forbidden =
        [
            "Npgsql",
            "Microsoft.Data.Sqlite",
            "Ambystech.Relate",
            "Microsoft.Extensions.AI",
            "IntoChat.Orleans",
            "Microsoft.Software.Orleans",
            "IntoChat.Persistence",
            "IntoChat.BrainHost",
            "IntoChat.Software",
            "IntoChat.Postgres",
            "IntoChat.Relate",
            "IntoChat.Chat",
            "IntoChat.Memory",
            "IntoChat.Marketplace",
            "IntoChat.UI.Host",
            "IntoChat.Knowledge",
            "IntoChat.Assistant",
            "IntoChat.Worker",
            "IntoChat.Aspire",
            "Microsoft.Playwright",
            "Microsoft.CodeAnalysis",
        ];

        foreach (var bad in forbidden)
        {
            Assert.DoesNotContain(referenced, r => string.Equals(bad, "Microsoft.Extensions.AI", StringComparison.OrdinalIgnoreCase)
                ? string.Equals(r, bad, StringComparison.OrdinalIgnoreCase)
                : r.StartsWith(bad, StringComparison.OrdinalIgnoreCase));
        }

        // os/IntoChat.OS must have zero InternalsVisibleTo pointing to software assemblies.
        var ivtTargets = osAssembly.GetCustomAttributes<System.Runtime.CompilerServices.InternalsVisibleToAttribute>()
            .Select(static a => a.AssemblyName)
            .ToList();
        string[] forbiddenIvt =
        [
            "IntoChat.Orleans",
            "IntoChat.Software",
            "IntoChat.Postgres",
            "IntoChat.Relate",
            "IntoChat.Chat",
            "IntoChat.Memory",
            "IntoChat.Marketplace",
            "IntoChat.UI.Host",
            "IntoChat.Knowledge",
            "IntoChat.Assistant",
        ];
        Assert.DoesNotContain(ivtTargets, static t => t.Contains(".Software.", StringComparison.OrdinalIgnoreCase));
        foreach (var bad in forbiddenIvt)
        {
            Assert.DoesNotContain(ivtTargets, t => t.StartsWith(bad, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void KernelHasZeroRoslynOrAppLoadContextAndSupportsNativeAot()
    {
        var kernelAssembly = typeof(IntoChat.Kernel.RuntimeModules).Assembly;
        var referenced = kernelAssembly.GetReferencedAssemblies()
            .Select(static r => r.Name ?? string.Empty)
            .ToList();

        Assert.DoesNotContain(referenced, r => r.StartsWith("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase));

        var root = FindRepoRoot();
        var kernelDir = Path.Combine(root, "os", "IntoChat.Kernel");
        var appLoadContextHits = Directory.EnumerateFiles(kernelDir, "*.cs", SearchOption.AllDirectories)
            .Where(static p => !IsBuildArtifact(p))
            .Where(static p => File.ReadAllText(p).Contains("AppLoadContext", StringComparison.Ordinal))
            .Select(p => Path.GetRelativePath(root, p))
            .ToList();
        Assert.True(appLoadContextHits.Count == 0, "os/IntoChat.Kernel must not reference AppLoadContext:\n" + string.Join('\n', appLoadContextHits));

        var kernelCsproj = File.ReadAllText(Path.Combine(kernelDir, "IntoChat.Kernel.csproj"));
        Assert.Contains("<IsAotCompatible>true</IsAotCompatible>", kernelCsproj, StringComparison.Ordinal);
        Assert.Contains("<PublishAot>true</PublishAot>", kernelCsproj, StringComparison.Ordinal);
    }

    [Fact]
    public void SdkAssemblyHasZeroEngineAiOsHostOrKernelReferences()
    {
        var sdkAssembly = typeof(ISoftware).Assembly;
        var referenced = sdkAssembly.GetReferencedAssemblies()
            .Select(static r => r.Name ?? string.Empty)
            .ToList();

        string[] forbidden =
        [
            "DigitalBrain.Engine",
            "DigitalBrain.Runtime.Orleans",
            "Microsoft.Extensions.AI",
            "IntoChat.OS",
            "IntoChat.Kernel",
            "IntoChat.Host",
            "Npgsql",
            "Ambystech.Relate",
        ];

        foreach (var bad in forbidden)
        {
            Assert.DoesNotContain(referenced, r => string.Equals(bad, "Microsoft.Extensions.AI", StringComparison.OrdinalIgnoreCase)
                ? string.Equals(r, bad, StringComparison.OrdinalIgnoreCase)
                : r.StartsWith(bad, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void OsLayerContainsZeroHardcodedIntoChatUiScreenStrings()
    {
        var root = FindRepoRoot();
        var osDir = Path.Combine(root, "os");
        var hits = Directory.EnumerateFiles(osDir, "*.cs", SearchOption.AllDirectories)
            .Where(static p => !IsBuildArtifact(p))
            .Where(static p => File.ReadAllText(p).Contains("IntoChat.UI.IScreen", StringComparison.Ordinal))
            .Select(p => Path.GetRelativePath(root, p))
            .ToList();

        Assert.True(hits.Count == 0, "os/* must not contain hardcoded \"IntoChat.UI.IScreen\" strings:\n" + string.Join('\n', hits));
    }

    [Fact]
    public void ModularSdkAssembliesEnforceAcyclicBoundaries()
    {
        var loadedNames = ProductionArchitecture.Assemblies
            .Select(static a => a.GetName().Name ?? string.Empty)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        string[] expectedSdk =
        [
            "IntoChat",
            "IntoChat.Sdk.Orleans",
            "IntoChat.Sdk.Secrets",
            "IntoChat.Sdk.Connectors",
            "IntoChat.Sdk.Settings",
            "IntoChat.Sdk.Identity",
            "IntoChat.Sdk.Cloud",
            "IntoChat.Sdk.UI",
            "IntoChat.Sdk.AI",
            "IntoChat.Sdk.Storage",
            "IntoChat.Sdk.Data",
            "IntoChat.Sdk.Memory",
            "IntoChat.Sdk.Tools",
            "IntoChat.Sdk.Sandbox",
        ];
        foreach (var name in expectedSdk)
        {
            Assert.Contains(name, loadedNames);
        }

        Assert.DoesNotContain("IntoChat.Sdk.Wire", loadedNames);
        Assert.DoesNotContain("IntoChat.UI", loadedNames);

        var coreRefs = typeof(ISoftware).Assembly.GetReferencedAssemblies().Select(static r => r.Name ?? string.Empty).ToArray();
        Assert.DoesNotContain(coreRefs, static r => r.StartsWith("IntoChat.Sdk.", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(coreRefs, static r => string.Equals(r, "Orleans.Runtime", StringComparison.OrdinalIgnoreCase));

        var osRefs = typeof(IntoChat.OS.Supervisor.OperatingSystemHost).Assembly.GetReferencedAssemblies().Select(static r => r.Name ?? string.Empty).ToArray();
        Assert.DoesNotContain(osRefs, static r => string.Equals(r, "IntoChat.Sdk.UI", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(osRefs, static r => string.Equals(r, "IntoChat.Sdk.Orleans", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SdkAndSoftwareAssembliesDeclareOnlyCanonicalNamespaces()
    {
        var violations = new List<string>();
        foreach (var asm in ProductionArchitecture.Assemblies)
        {
            var expectedRoot = asm.GetName().Name;
            if (string.IsNullOrWhiteSpace(expectedRoot)) { continue; }
            if (!expectedRoot.StartsWith("IntoChat.Sdk.", StringComparison.Ordinal)
                && !expectedRoot.Contains(".Software.", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var type in asm.GetTypes())
            {
                if (type.Namespace is null
                    || type.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false)
                    || type.IsDefined(typeof(System.CodeDom.Compiler.GeneratedCodeAttribute), inherit: false)
                    || type.Namespace.StartsWith("OrleansCodeGen", StringComparison.Ordinal)
                    || type.Namespace.StartsWith("IntoChat.Generated", StringComparison.Ordinal)
                    || type.Namespace.StartsWith("System.Text.RegularExpressions.Generated", StringComparison.Ordinal)
                    || type.Namespace.StartsWith("Microsoft.AspNetCore.Http.Generated", StringComparison.Ordinal)
                    || type.Namespace.StartsWith("Microsoft.Extensions.Configuration.Binder.SourceGeneration", StringComparison.Ordinal)
                    || type.Namespace.StartsWith("Xunit.AutoGenerated", StringComparison.Ordinal)
                    || type.Namespace.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!string.Equals(type.Namespace, expectedRoot, StringComparison.Ordinal)
                    && !type.Namespace.StartsWith(expectedRoot + ".", StringComparison.Ordinal))
                {
                    violations.Add($"{expectedRoot}: {type.FullName}");
                }
            }
        }

        Assert.True(violations.Count == 0, "Non-canonical SDK/Software namespaces:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void NoEvictedFrameworkOrLegacyModuleDirectoriesExist()
    {
        var root = FindRepoRoot();
        var existing = EvictedDumpDirectories
            .Where(relative => Directory.Exists(Path.Combine(root, relative)))
            .ToList();

        Assert.True(existing.Count == 0, "Evicted or retired directories still exist:\n" + string.Join('\n', existing));
    }

    private static bool IsBuildArtifact(string path)
        => path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part is "bin" or "obj" or "artifacts");

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, SolutionFile))) { return dir.FullName; }
        }

        throw new InvalidOperationException($"{SolutionFile} not found above {AppContext.BaseDirectory}.");
    }
}
