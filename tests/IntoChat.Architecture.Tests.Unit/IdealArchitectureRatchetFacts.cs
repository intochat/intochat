using System.Reflection;
using Orleans;

namespace IntoChat.Architecture.Tests.Unit;

/// <summary>
/// Monotonic architecture ratchets for Waves 0-3 (09_IDEAL_ARCHITECTURE_SDK_AND_FRAMEWORK_PROPOSALS.md §8).
/// Ceilings prevent any new violations from entering immediately and burn down to 0 across Waves 1-3.
/// </summary>
public sealed class IdealArchitectureRatchetFacts
{
    // Target Wave 3: 0 (ACHIEVED Wave 3C-2)
    private const int SoftwareToIntoChatOsRefCeiling = 0;
    // Target Wave 3: 0 (ACHIEVED Wave 3C-1)
    private const int PeerSoftwareImplRefCeiling = 0;
    // Target Wave 1/3: 0 (ACHIEVED Wave 3A)
    private const int DelegateSoupConstructorCeiling = 0;
    // Target Wave 3: 0 (ACHIEVED Wave 3A)
    private const int ServiceProviderInSoftwareCeiling = 0;
    // Target Wave 1: 0 (ACHIEVED)
    private const int AdHocNewHttpClientCeiling = 0;
    // Target Wave 2: 0 (ACHIEVED)
    private const int UnconditionalTrimAotSuppressionCeiling = 0;
    // Target Wave 3: 0 (ACHIEVED Wave 3D)
    private const int LegacyModulesNamespaceCeiling = 0;
    // Target Wave 3: 0 (ACHIEVED Wave 3A)
    private const int GlobalAliasAndWallClockCeiling = 0;
    // Target Wave 2: 0 (ACHIEVED)
    private const int ManualModuleInitializerBridgeCeiling = 0;
    // Target Wave 3: 0 (ACHIEVED Wave 3B)
    private const int SoftwarePackagesMissingContractsOrTestsCeiling = 0;

    [Fact]
    public void SoftwareToIntoChatOsReferencesDoNotExceedRatchetCeiling()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var violations = ArchitectureSourceScanner.FindSoftwareToIntoChatOsReferences(root);
        Assert.True(
            violations.Count <= SoftwareToIntoChatOsRefCeiling,
            $"software/* -> IntoChat.OS references ({violations.Count}) exceeded ceiling ({SoftwareToIntoChatOsRefCeiling}):\n{string.Join('\n', violations)}");
    }

    [Fact]
    public void PeerSoftwareImplementationReferencesDoNotExceedRatchetCeiling()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var violations = ArchitectureSourceScanner.FindPeerSoftwareImplementationReferences(root);
        Assert.True(
            violations.Count <= PeerSoftwareImplRefCeiling,
            $"Peer software implementation references ({violations.Count}) exceeded ceiling ({PeerSoftwareImplRefCeiling}):\n{string.Join('\n', violations)}");
    }

    [Fact]
    public void DelegateSoupConstructorsDoNotExceedRatchetCeiling()
    {
        var violations = new List<string>();
        foreach (var type in ProductionArchitecture.Types)
        {
            if (type.IsAbstract || type.IsInterface) { continue; }
            foreach (var ctor in type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                var delegates = ctor.GetParameters()
                    .Where(static p => typeof(Delegate).IsAssignableFrom(p.ParameterType))
                    .ToArray();
                if (delegates.Length > 1 || delegates.Any(static p => p.ParameterType == typeof(Func<CancellationToken, Task<string?>>)))
                {
                    violations.Add($"{type.FullName} ({delegates.Length} delegate params)");
                    break;
                }
            }
        }

        Assert.True(
            violations.Count <= DelegateSoupConstructorCeiling,
            $"Delegate-soup constructors ({violations.Count}) exceeded ceiling ({DelegateSoupConstructorCeiling}):\n{string.Join('\n', violations)}");
    }

    [Fact]
    public void ServiceProviderInjectionsInSoftwareDoNotExceedRatchetCeiling()
    {
        var violations = new List<string>();
        foreach (var type in ProductionArchitecture.Types)
        {
            var asmName = type.Assembly.GetName().Name ?? string.Empty;
            if (type.IsAbstract || type.IsInterface || asmName.StartsWith("IntoChat.OS", StringComparison.Ordinal) || asmName.StartsWith("IntoChat.Kernel", StringComparison.Ordinal) || asmName.StartsWith("IntoChat.Sdk", StringComparison.Ordinal) || asmName == "IntoChat" || asmName == "IntoChat.Testing" || asmName.StartsWith("DigitalBrain", StringComparison.Ordinal))
            {
                continue;
            }

            var hasSp = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Any(static c => c.GetParameters().Any(static p => p.ParameterType == typeof(IServiceProvider)));
            if (hasSp)
            {
                violations.Add($"{asmName}: {type.FullName}");
            }
        }

        Assert.True(
            violations.Count <= ServiceProviderInSoftwareCeiling,
            $"IServiceProvider constructor injections in software ({violations.Count}) exceeded ceiling ({ServiceProviderInSoftwareCeiling}):\n{string.Join('\n', violations)}");
    }

    [Fact]
    public void ZeroRawSecretDelegateConstructorsExistInProduction()
    {
        var violations = new List<string>();
        foreach (var type in ProductionArchitecture.Types)
        {
            if (type.IsAbstract || type.IsInterface) { continue; }
            foreach (var ctor in type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (ctor.GetParameters().Any(static p => p.ParameterType == typeof(Func<CancellationToken, Task<string?>>)))
                {
                    violations.Add(type.FullName ?? type.Name);
                    break;
                }
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void SoftwarePublicSurfaceIsStrictlyContractsDescriptorOptionsAndSpecs()
    {
        var violations = new List<string>();
        foreach (var type in ProductionArchitecture.SoftwareTypes)
        {
            if (!type.IsPublic) { continue; }
            var isAllowed = type.IsInterface
                || typeof(IntoChat.Software.ISoftware).IsAssignableFrom(type)
                || typeof(DigitalBrain.Signal).IsAssignableFrom(type)
                || type.IsDefined(typeof(GenerateSerializerAttribute), inherit: false)
                || type.IsEnum
                || type.Name.EndsWith("Options", StringComparison.Ordinal)
                || type.Name.EndsWith("OptionsValidator", StringComparison.Ordinal)
                || type.Name.Contains("Reqnroll", StringComparison.Ordinal)
                || (type.Namespace?.StartsWith("IntoChat.Generated", StringComparison.Ordinal) == true)
                || (type.Namespace?.EndsWith(".Specs", StringComparison.Ordinal) == true)
                || (type.Namespace?.Contains(".Specs.", StringComparison.Ordinal) == true);

            if (!isAllowed)
            {
                violations.Add($"{type.Assembly.GetName().Name}: {type.FullName}");
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void SoftwareProductionCodeNeverReferencesTestNamespaces()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        string[] banned = ["using Xunit", "using Reqnroll", "using IntoChat.Testing", "using Orleans.TestingHost"];
        var violations = ArchitectureSourceScanner.FindSoftwareFilesOutsideSpecsContaining(root, banned);
        Assert.Empty(violations);
    }

    [Fact]
    public void AdHocNewHttpClientInProductionDoesNotExceedRatchetCeiling()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var violations = ArchitectureSourceScanner.FindPatternHits(
            root,
            ["os", "software"],
            ArchitectureSourceScanner.HasAdHocNewHttpClient);
        Assert.True(
            violations.Count <= AdHocNewHttpClientCeiling,
            $"Ad-hoc new HttpClient files ({violations.Count}) exceeded ceiling ({AdHocNewHttpClientCeiling}):\n{string.Join('\n', violations)}");
    }

    [Fact]
    public void UnconditionalTrimAndAotSuppressionsDoNotExceedRatchetCeiling()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var violations = ArchitectureSourceScanner.FindPatternHits(
            root,
            ["sdk", "os", "software"],
            static text => text.Contains("UnconditionalSuppressMessage", StringComparison.Ordinal)
                && (text.Contains("\"IL2", StringComparison.Ordinal) || text.Contains("\"IL3", StringComparison.Ordinal)));
        Assert.True(
            violations.Count <= UnconditionalTrimAotSuppressionCeiling,
            $"Unconditional IL2xxx/IL3xxx suppression files ({violations.Count}) exceeded ceiling ({UnconditionalTrimAotSuppressionCeiling}):\n{string.Join('\n', violations)}");
    }

    [Fact]
    public void LegacyIntoChatModulesNamespacesDoNotExceedRatchetCeiling()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var violations = ArchitectureSourceScanner.FindPatternHits(
            root,
            ["sdk", "os", "software", "tools"],
            ArchitectureSourceScanner.HasLegacyModulesNamespace);
        Assert.True(
            violations.Count <= LegacyModulesNamespaceCeiling,
            $"Legacy IntoChat.Modules.* namespace files ({violations.Count}) exceeded ceiling ({LegacyModulesNamespaceCeiling}):\n{string.Join('\n', violations)}");
    }

    [Fact]
    public void SoftwareManifestsUseCanonicalSoftwareOptionsSection()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var softwareDir = Path.Combine(root, "software");
        var violations = Directory
            .EnumerateFiles(softwareDir, "package.manifest.json", SearchOption.AllDirectories)
            .Where(static path => File.ReadAllText(path).Contains("IntoChatOS:Modules:", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(root, path))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void GlobalAliasesAndWallClockCallsDoNotExceedRatchetCeiling()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var violations = ArchitectureSourceScanner.FindPatternHits(
            root,
            ["sdk", "os", "software", "tools"],
            ArchitectureSourceScanner.HasGlobalAliasOrWallClock);
        Assert.True(
            violations.Count <= GlobalAliasAndWallClockCeiling,
            $"global:: or wall-clock files ({violations.Count}) exceeded ceiling ({GlobalAliasAndWallClockCeiling}):\n{string.Join('\n', violations)}");
    }

    [Fact]
    public void ManualModuleInitializerBridgeRegistrationsDoNotExceedRatchetCeiling()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var violations = ArchitectureSourceScanner.FindPatternHits(
            root,
            ["os", "software"],
            static text => text.Contains("ContractGrainBridge.Register", StringComparison.Ordinal));
        Assert.True(
            violations.Count <= ManualModuleInitializerBridgeCeiling,
            $"Manual ContractGrainBridge.Register files ({violations.Count}) exceeded ceiling ({ManualModuleInitializerBridgeCeiling}):\n{string.Join('\n', violations)}");
    }

    [Fact]
    public void SoftwarePackagesMissingUnitTestsOrContractsDoNotExceedRatchetCeiling()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var violations = ArchitectureSourceScanner.FindSoftwarePackagesMissingContractsOrUnitTests(root);
        Assert.True(
            violations.Count <= SoftwarePackagesMissingContractsOrTestsCeiling,
            $"Software packages missing Contracts or UnitTests ({violations.Count}) exceeded ceiling ({SoftwarePackagesMissingContractsOrTestsCeiling}):\n{string.Join('\n', violations)}");
    }

    [Fact]
    public void StatefulOrleansGrainsExposeExactlyOnePublicConstructor()
    {
        var violations = new List<string>();
        foreach (var type in ProductionArchitecture.Types)
        {
            if (type.IsAbstract || type.IsInterface || !typeof(Grain).IsAssignableFrom(type))
            {
                continue;
            }

            var allCtors = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var hasPersistentStateCtor = allCtors.Any(static c => c.GetParameters().Any(IsPersistentStateParameter));
            if (!hasPersistentStateCtor)
            {
                continue;
            }

            var publicCtors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
            if (publicCtors.Length != 1 || !publicCtors[0].GetParameters().Any(IsPersistentStateParameter))
            {
                violations.Add($"{type.FullName} (publicCtors={publicCtors.Length})");
            }
        }

        Assert.Empty(violations);
    }

    private static bool IsPersistentStateParameter(ParameterInfo parameter)
        => parameter.ParameterType.IsGenericType
            && parameter.ParameterType.GetGenericTypeDefinition().FullName == "Orleans.Runtime.IPersistentState`1";
}
