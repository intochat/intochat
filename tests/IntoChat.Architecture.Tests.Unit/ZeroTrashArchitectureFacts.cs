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
            "Microsoft.Extensions.AI",
            "Npgsql",
            "Microsoft.Data.Sqlite",
            "Ambystech.Relate",
        ];

        var violations = referenced
            .Where(r => forbiddenExact.Contains(r, StringComparer.OrdinalIgnoreCase))
            .ToArray();

        Assert.True(violations.Length == 0, "Ring-0 IntoChat.OS must not reference DB or MEAI runtime:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void DigitalBrainNeuronInheritsOrleansGrainAndDeletedStorageTrashNeverReturns()
    {
        Assert.True(typeof(global::Orleans.Grain).IsAssignableFrom(typeof(DigitalBrain.Neuron)));
        Assert.True(typeof(DigitalBrain.INeuron).IsAssignableFrom(typeof(DigitalBrain.Neuron)));

        string[] deletedTrash =
        [
            "IntoChat.State.IBrainVectorStore",
            "IntoChat.State.IBrainStateStore",
            "IntoChat.State.IBrainGraphStore",
            "IntoChat.State.IBrainCasStore",
            "IntoChat.State.IBrainStorageSuite",
            "IntoChat.Software.Qdrant.QdrantVectorStore",
            "DigitalBrain.Runtime.Orleans.Topology.BrainGraphGrain",
            "DigitalBrain.Runtime.Orleans.Neurons.OrleansNeuronRegistry",
            "DigitalBrain.Runtime.Orleans.Neurons.NeuronActivationGrain",
            "DigitalBrain.Runtime.Orleans.Persistence.IBrainPersistenceStore",
            "IntoChat.Behaviors.IBehaviorTopology",
            "IntoChat.Behaviors.SynapsePatchRequest",
            "IntoChat.Modules.Infrastructure.Secrets.Contracts.ICredentialVault",
            "IntoChat.Secrets.ISecretStore",
            "IntoChat.Modules.Apps.IAppSettings",
            "IntoChat.Sdk.IFolder",
            "IntoChat.UI.ScreenGrainBase`1",
            "IntoChat.Contracts.ToolSchema",
            "IntoChat.Contracts.ToolSchemas",
            "IntoChat.Ask",
            "IntoChat.Units.AskProgressHub",
            "IntoChat.Signals.Watch.WatchStream`1",
            "IntoChat.Signals.SignalTelemetry",
            "IntoChat.Observation.IBrainActivityTap",
            "IntoChat.Primitives.Caching.BoundedCache`2",
            "IntoChat.Units.SynapseAttribute",
            "IntoChat.Units.StateAttribute",
            "IntoChat.Units.IStateReader",
            "IntoChat.Kernel.CallScheduling",
            "IntoChat.Access.UploadScope",
            "IntoChat.Operations.OperationStarted",
            "IntoChat.Primitives.Time.Tick",
            "IntoChat.Rules.Transition`1",
            "IntoChat.BrainEvent`1",
            "IntoChat.Signals.Created",
            "IntoChat.Causation",
            "IntoChat.Signals.CallStarted",
            "IntoChat.Signals.Watch.IInitialSignalWait",
            "IntoChat.Signals.WebhookReceived",
            "IntoChat.Host.Runtime.IBrainTopologySeed",
            "IntoChat.SynapseStarted",
            "IntoChat.SynapseFinished",
            "IntoChat.SynapseFailed",
            "IntoChat.ILogic`1",
            "IntoChat.Neurons.InterleavesWhenAttribute",
            "IntoChat.Neurons.ReentrantAttribute",
            "IntoChat.Neurons.DurableNeuronAttribute",
            "IntoChat.Access.ICallerContext",
            "IntoChat.Invocation.UnionJsonConverterFactory",
            "IntoChat.Invocation.GrainContractAttribute",
            "IntoChat.Gap",
            "IntoChat.Signals.Watch.ISelectiveWatch",
            "IntoChat.Signals.Watch.ISignalDelivery",
            "IntoChat.Signals.Watch.SignalDeliveries",
            "IntoChat.Software.ScreenDescriptor",
            "IntoChat.Software.SoftwareDescriptorResolver",
            "IntoChat.NeuronKeys",
            "IntoChat.Modules.Apps.AppSubscriptions",
            "IntoChat.State.ExportableStateAttribute",
            "IntoChat.Neurons.StatelessNeuronAttribute",
            "IntoChat.Neurons.ReactsAttribute",
            "IntoChat.Access.OwnerDelegateAttribute",
        ];

        var found = ProductionArchitecture.Types
            .Where(t => t.FullName is { } fn && deletedTrash.Contains(fn, StringComparer.Ordinal))
            .Select(t => $"{t.Assembly.GetName().Name}: {t.FullName}")
            .ToList();

        Assert.True(found.Count == 0, "Deleted trash types resurrected:\n" + string.Join('\n', found));
    }

    [Fact]
    public void ZeroShadowActorRuntimeTypesExist()
    {
        string[] forbiddenTypes =
        [
            "IntoChat.Neurons.Neuron",
            "IntoChat.Neurons.Neuron`1",
            "IntoChat.AggregateGrainBase",
            "IntoChat.AggregateGrainBase`1",
            "IntoChat.UI.UIGrain`1",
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

    [Fact]
    public void FlutterUiHasZeroMaterialCupertinoMixOrPartOfBloat()
    {
        var root = FindRepoRoot();
        var pubspecPath = Path.Combine(root, "ui", "pubspec.yaml");
        Assert.True(File.Exists(pubspecPath), "Missing ui/pubspec.yaml");
        var pubspec = File.ReadAllText(pubspecPath);
        Assert.Contains("uses-material-design: false", pubspec, StringComparison.Ordinal);
        Assert.DoesNotContain("\n  mix:", pubspec, StringComparison.Ordinal);
        Assert.DoesNotContain("\n  gpt_markdown:", pubspec, StringComparison.Ordinal);

        var violations = new List<string>();
        foreach (var sub in new[] { Path.Combine("ui", "lib"), Path.Combine("ui", "test") })
        {
            var dir = Path.Combine(root, sub);
            if (!Directory.Exists(dir)) { continue; }
            foreach (var file in Directory.EnumerateFiles(dir, "*.dart", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/src/generated/", StringComparison.OrdinalIgnoreCase)) { continue; }
                var text = File.ReadAllText(file);
                if (text.Contains("import 'package:flutter/material.dart'", StringComparison.Ordinal) ||
                    text.Contains("import \"package:flutter/material.dart\"", StringComparison.Ordinal))
                {
                    violations.Add($"{rel}: forbidden package:flutter/material.dart import");
                }
                if (text.Contains("import 'package:flutter/cupertino.dart'", StringComparison.Ordinal) ||
                    text.Contains("import \"package:flutter/cupertino.dart\"", StringComparison.Ordinal))
                {
                    violations.Add($"{rel}: forbidden package:flutter/cupertino.dart import");
                }
                if (text.Contains("import 'package:mix/", StringComparison.Ordinal) ||
                    text.Contains("import \"package:mix/", StringComparison.Ordinal))
                {
                    violations.Add($"{rel}: forbidden package:mix/ import");
                }
                if (rel.StartsWith("ui/lib/", StringComparison.Ordinal) &&
                    (text.StartsWith("part of ", StringComparison.Ordinal) || text.Contains("\npart of ", StringComparison.Ordinal)))
                {
                    violations.Add($"{rel}: forbidden part-of file shredding");
                }
            }
        }

        Assert.True(violations.Count == 0, "Flutter sovereign UI purity violations:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void CallsSoftwareStaysConsolidatedAndFlutterHasZeroCallsBypass()
    {
        var root = FindRepoRoot();
        var callsDir = Path.Combine(root, "software", "intochat", "calls");
        var callsFiles = Directory.EnumerateFiles(callsDir, "*", SearchOption.AllDirectories)
            .Where(static p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.True(callsFiles.Length <= 20, $"IntoChat.Software.Calls must stay <= 20 files, found {callsFiles.Length}.");

        foreach (var legacyDir in new[] { "Application", "Domain", "Infrastructure", "Presentation" })
        {
            Assert.False(Directory.Exists(Path.Combine(callsDir, legacyDir)), $"Legacy Calls folder must not exist: {legacyDir}");
        }

        var uiLib = Path.Combine(root, "ui", "lib");
        var bypassHits = Directory.EnumerateFiles(uiLib, "*.dart", SearchOption.AllDirectories)
            .Where(static f => File.ReadAllText(f).Contains("CallsStageScreen", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(root, f))
            .ToArray();
        Assert.Empty(bypassHits);
    }

    [Fact]
    public void ZeroHardcodedDeveloperPathsOrSliceTestTrashExist()
    {
        var root = FindRepoRoot();
        string[] forbiddenSubstrings =
        [
            "\\.gemini\\",
            "/.gemini/",
            "antigravity\\brain",
            "antigravity/brain",
            "C:\\Users\\vhorb",
            "C:/Users/vhorb",
            "ScreenshotDir = @\"",
        ];
        string[] extensions = [".cs", ".dart", ".json", ".yaml", ".csproj"];
        var violations = new List<string>();

        foreach (var top in new[] { "sdk", "os", "software", "tools", "tests", Path.Combine("ui", "lib"), Path.Combine("ui", "test") })
        {
            var topPath = Path.Combine(root, top);
            if (!Directory.Exists(topPath))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(topPath, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/.dart_tool/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/build/", StringComparison.OrdinalIgnoreCase)
                    || rel.EndsWith("/ZeroTrashArchitectureFacts.cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var fileName = Path.GetFileName(file);
                if (rel.StartsWith("tests/IntoChat.Tests.E2E/", StringComparison.OrdinalIgnoreCase)
                    && fileName.StartsWith("V16Slice", StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add($"{rel}: forbidden slice-numbered E2E test file");
                }

                if (!extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                var text = File.ReadAllText(file);
                foreach (var forbidden in forbiddenSubstrings)
                {
                    if (text.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
                    {
                        violations.Add($"{rel}: forbidden hardcoded path '{forbidden}'");
                    }
                }
            }
        }

        Assert.True(violations.Count == 0, "Hardcoded developer paths or slice test trash found:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void FlutterUiIsNeuronDrivenWithZeroHardcodedScreenBypasses()
    {
        var root = FindRepoRoot();
        var uiLib = Path.Combine(root, "ui", "lib");
        Assert.False(Directory.Exists(Path.Combine(uiLib, "features", "chat")), "Hardcoded ui/lib/features/chat bypass must not exist.");
        Assert.False(Directory.Exists(Path.Combine(uiLib, "features", "activity")), "Hardcoded ui/lib/features/activity polling bypass must not exist.");

        string[] forbiddenSymbols =
        [
            "ChatWorkspaceScreen",
            "StandaloneConsoleScreen",
            "kConsoleQuickActions",
            "ActivityAndNotificationsController",
            "IcThinkingDrawer",
            "IcToolCallCard",
            "IcTransferActivityPill",
            "IcTransferActivityPopover",
            "IcCommandCenter",
            "IcAppShell",
            "IcListView",
            "IcAvatar",
            "IcSkeleton",
            "IcPagerControl",
            "IcTitleBar",
            "IcSecureWindow",
            "IcTeachingTip",
            "IcTooltip",
        ];

        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(uiLib, "*.dart", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var text = File.ReadAllText(file);
            foreach (var sym in forbiddenSymbols)
            {
                if (text.Contains(sym, StringComparison.Ordinal))
                {
                    violations.Add($"{rel}: forbidden bypassed/deleted UI symbol '{sym}'");
                }
            }
        }

        Assert.True(violations.Count == 0, "Flutter neuron-first UI purity violations:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void ZeroWireframeAnnotationsOrMockLeaksInProductionScreens()
    {
        var root = FindRepoRoot();
        string[] forbiddenMocks =
        [
            "AutoFocus [0]",
            "NORD-4821",
            "Book1.xlsx",
            "dark_tokens.json",
            "Zero Unicode emoji vector dock",
            "Studio Condenser USB",
            "Spatial Headphones",
            "Captured speech (",
        ];
        var violations = new List<string>();

        foreach (var top in new[] { "software", "sdk", "os", Path.Combine("ui", "lib") })
        {
            var topPath = Path.Combine(root, top);
            if (!Directory.Exists(topPath)) { continue; }
            foreach (var file in Directory.EnumerateFiles(topPath, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/Specs/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var ext = Path.GetExtension(file);
                if (!string.Equals(ext, ".cs", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(ext, ".dart", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var text = File.ReadAllText(file);
                foreach (var mock in forbiddenMocks)
                {
                    if (text.Contains(mock, StringComparison.Ordinal))
                    {
                        violations.Add($"{rel}: forbidden wireframe/mock leak '{mock}'");
                    }
                }
            }
        }

        Assert.True(violations.Count == 0, "Wireframe annotation or mock leaks found in production code:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void UiShellHasZeroMultiFilePartialEndpointGodClasses()
    {
        var root = FindRepoRoot();
        var sharedDir = Path.Combine(root, "software", "intochat", "ui", "Internal", "Shell", "Shared");
        Assert.True(Directory.Exists(sharedDir), $"Expected directory '{sharedDir}' to exist.");

        var forbiddenPartials = Directory.EnumerateFiles(sharedDir, "*Endpoints.*.cs", SearchOption.TopDirectoryOnly)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .ToArray();
        Assert.True(forbiddenPartials.Length == 0,
            "Multi-file partial endpoint god-classes are forbidden; decompose into cohesive single-file endpoint classes:\n"
            + string.Join('\n', forbiddenPartials));
    }
}
