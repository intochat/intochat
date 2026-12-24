using IntoChat.Host.Custody;
using IntoChat.Software;

namespace IntoChat.Architecture.Tests.Unit;

/// <summary>
/// Permanent zero-trash architecture ratchets locking the Option A refactoring:
/// native Orleans grains + pure DigitalBrain CSR/Signal routing + OrleansSoftware + canonical software config.
/// </summary>
public sealed class ZeroTrashArchitectureFacts
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate IntoChat.slnx above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void ZeroContractsExternalDirectoriesExist()
    {
        var root = FindRepoRoot();
        var violations = new List<string>();
        foreach (var top in new[] { "sdk", "os", "software", "tools" })
        {
            var topPath = Path.Combine(root, top);
            if (!Directory.Exists(topPath))
            {
                continue;
            }

            foreach (var dir in Directory.EnumerateDirectories(topPath, "External", SearchOption.AllDirectories))
            {
                if (dir.Contains($"{Path.DirectorySeparatorChar}Contracts{Path.DirectorySeparatorChar}External", StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add(Path.GetRelativePath(root, dir));
                }
            }
        }

        Assert.True(violations.Count == 0, "Forbidden Contracts/External directories found:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void ZeroLegacyModuleShimsOrFoldersExist()
    {
        var root = FindRepoRoot();
        string[] forbiddenPaths =
        [
            Path.Combine("sdk", "IntoChat", "Modules"),
            Path.Combine("os", "IntoChat.OS", "Modules"),
            Path.Combine("os", "IntoChat.OS", "Custody", "LegacyIdentity"),
            Path.Combine("software", "IntoChat.Software.csproj"),
            Path.Combine("tests", "IntoChat.Tests.Support", "TestOS"),
        ];

        foreach (var relative in forbiddenPaths)
        {
            var full = Path.Combine(root, relative);
            Assert.False(Directory.Exists(full) || File.Exists(full), $"Legacy path must not exist: {relative}");
        }

        var sdkAssembly = typeof(ISoftware).Assembly;
        Assert.Null(sdkAssembly.GetType("IntoChat.Modules.Configuration.ModuleConfiguration"));
        Assert.DoesNotContain(typeof(ISoftware).GetMembers(), static m => string.Equals(m.Name, "LegacyModuleKey", StringComparison.Ordinal));

        var modulePropViolations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(root, "*.targets", SearchOption.TopDirectoryOnly)))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}artifacts{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (File.ReadAllText(file).Contains("IsIntoChatOSModule", StringComparison.Ordinal))
            {
                modulePropViolations.Add(Path.GetRelativePath(root, file));
            }
        }

        Assert.True(modulePropViolations.Count == 0, "Legacy IsIntoChatOSModule property found in:\n" + string.Join('\n', modulePropViolations));
    }

    [Fact]
    public void RingZeroCustodyAssemblyHasZeroOrleansOrMeaiReferences()
    {
        var custodyAssembly = typeof(IMasterKeyCustody).Assembly;
        var referenced = custodyAssembly.GetReferencedAssemblies()
            .Select(static r => r.Name ?? string.Empty)
            .ToArray();

        string[] forbiddenExact =
        [
            "Orleans.Runtime",
            "Orleans.Core",
            "Orleans.Server",
            "Orleans.Reminders",
            "Orleans.Persistence.AdoNet",
            "Orleans.Clustering.AdoNet",
            "Orleans.Dashboard",
            "DigitalBrain.Runtime.Orleans",
            "Microsoft.Extensions.AI",
        ];

        var violations = referenced
            .Where(r => forbiddenExact.Contains(r, StringComparer.OrdinalIgnoreCase))
            .ToArray();

        Assert.True(violations.Length == 0, "Ring-0 IntoChat.OS must not reference Orleans runtime or MEAI runtime:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void ZeroShadowActorRuntimeTypesExist()
    {
        string[] forbiddenTypes =
        [
            "IntoChat.Neurons.Neuron",
            "IntoChat.Neurons.Neuron`1",
            "IntoChat.UI.Screen`1",
            "IntoChat.Host.Runtime.OsNeuronRpcInvokeSignal",
            "IntoChat.Host.Runtime.HostWireRegistry",
            "IntoChat.Persistence.INeuronPersistentStateGrain",
            "IntoChat.Persistence.NeuronPersistentStateGrain",
            "IntoChat.Host.Operations.OperationNeuron",
        ];

        var violations = new List<string>();
        foreach (var type in ProductionArchitecture.Types)
        {
            if (type.FullName is { } fullName && forbiddenTypes.Contains(fullName, StringComparer.Ordinal))
            {
                violations.Add($"{type.Assembly.GetName().Name}: {fullName}");
            }
        }

        Assert.True(violations.Count == 0, "Shadow actor runtime types must not exist:\n" + string.Join('\n', violations));
    }
}
