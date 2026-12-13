using System.Reflection;
using System.Xml.Linq;

namespace IntoChat.OS.Architecture.Tests.Unit;

// #642 Pillar 3: the contracts fold into five bounded contexts, one Contracts assembly each (AI, Workspace, Roslyn, Plugins,
// Identity). A context names only the contexts below it, both in its assembly references and in the types its contracts
// name. IntoChat.OS.Contracts keeps the sandbox process wire and forwards every type it held before the split, so stored
// synapse builds that name it keep loading. The shared kernel (IntoChat.OS, DigitalBrain) stays outside the five.
public sealed class BoundedContextContractsFacts
{
    internal const string AI = "AI", Workspace = "Workspace", Roslyn = "Roslyn", Plugins = "Plugins", Identity = "Identity", Mesh = "Mesh", ComputeFabric = "ComputeFabric", SystemLifecycle = "SystemLifecycle", SandboxWire = "SandboxWire";

    internal const string Shared = "IntoChat.OS.Contracts";

    // Each context's one Contracts assembly.
    internal static readonly Dictionary<string, string> Assemblies = new(StringComparer.Ordinal)
    {
        ["IntoChat.OS.Modules.AI.Contracts"] = AI,
        ["IntoChat.OS.Modules.Workspace.Contracts"] = Workspace,
        ["IntoChat.OS.Modules.Roslyn.Contracts"] = Roslyn,
        ["IntoChat.OS.Modules.Plugins.Contracts"] = Plugins,
        ["IntoChat.OS.Modules.Identity.Contracts"] = Identity,
        ["IntoChat.Mesh.Contracts"] = Mesh,
        ["IntoChat.ComputeFabric.Contracts"] = ComputeFabric,
        ["IntoChat.SystemLifecycle.Contracts"] = SystemLifecycle,
        [Shared] = SandboxWire,
    };

    internal static readonly Dictionary<string, string[]> Allowed = new(StringComparer.Ordinal)
    {
        [Identity] = [],
        [Roslyn] = [],
        [Mesh] = [],
        [ComputeFabric] = [],
        [SystemLifecycle] = [],
        [AI] = [Identity],
        [Plugins] = [AI, Identity],
        [Workspace] = [AI, Plugins, Roslyn, Identity, Mesh],
        // The shared assembly only forwards; it references every context it forwards to, and no context references it.
        [SandboxWire] = [AI, Workspace, Roslyn, Plugins, Identity],
    };

    // Namespace prefix -> the context whose vocabulary it is; the longest prefix wins, on whole segments.
    internal static readonly (string Prefix, string Context)[] Namespaces =
    [
        ("IntoChat.OS.Modules.AI", AI), ("IntoChat.OS.Modules.Devices", AI),
        ("IntoChat.OS.Modules.Apps", Workspace), ("IntoChat.OS.Modules.Flutter", Workspace),
        ("IntoChat.OS.Modules.UI.Controls", Workspace), ("IntoChat.OS.Modules.Behaviors", Workspace),
        ("IntoChat.SoftwareEngineering.Contracts", Workspace),
        ("IntoChat.OS.Modules.Microsoft.Roslyn", Roslyn),
        ("IntoChat.OS.Modules.Mcp", Plugins), ("IntoChat.OS.Modules.Tools", Plugins),
        ("IntoChat.OS.Modules.Microsoft.GitHub", Plugins), ("IntoChat.OS.Modules.Microsoft.Playwright", Plugins),
        ("IntoChat.OS.Modules.Salesforce", Plugins), ("IntoChat.OS.Modules.Linear", Plugins), ("IntoChat.OS.Modules.Integrations", Plugins), ("IntoChat.OS.Modules.Google", Plugins),
        ("IntoChat.OS.Modules.Web", Plugins), ("IntoChat.OS.Modules.ArtCraft", Plugins),
        ("IntoChat.Muncly", Plugins), ("IntoChat.Treg", Plugins),
        ("IntoChat.OS.Modules.Identity.Contracts", Identity),
        ("IntoChat.Mesh", Mesh),
        ("IntoChat.ComputeFabric", ComputeFabric),
        ("IntoChat.SystemLifecycle", SystemLifecycle),
        ("IntoChat.OS.Sandbox.Wire", SandboxWire), ("IntoChat.OS.Contracts", SandboxWire),
    ];

    // Types that moved to another context but keep their namespace, which is their wire identity (Orleans alias, JSON, the
    // runtime protocol). Exact names; this list may only shrink.
    internal static readonly Dictionary<string, string> KeptNamespaces = new(StringComparer.Ordinal)
    {
        // M9, M10: memory names them.
        ["IntoChat.OS.Modules.Flutter.Conversations.EntryId"] = AI,
        ["IntoChat.OS.Modules.Flutter.Conversations.EntryIdJsonConverter"] = AI,
        ["IntoChat.OS.Modules.Apps.BotMemoryScope"] = AI,
        // The conversation-migration port hands back Workspace conversation entries.
        ["IntoChat.OS.Modules.AI.Conversations.ConversationMigrationResult"] = Workspace,
        ["IntoChat.OS.Modules.AI.Conversations.ConversationMigrationStatus"] = Workspace,
        ["IntoChat.OS.Modules.AI.Conversations.IConversationMigrationService"] = Workspace,
        // The paired-PC engineering wire names Workspace flow types.
        ["IntoChat.OS.Modules.Devices.ConnectedEngineeringRequest"] = Workspace,
        ["IntoChat.OS.Modules.Devices.ConnectedEngineeringChangeSet"] = Workspace,
        ["IntoChat.OS.Modules.Devices.ConnectedEngineeringResponse"] = Workspace,
        ["IntoChat.OS.Modules.Devices.EngineeringStreamChunk"] = Workspace,
        ["IntoChat.OS.Modules.Devices.IClientEngineeringConsent"] = Workspace,
        ["IntoChat.OS.Modules.Devices.ILocalEngineeringExecutor"] = Workspace,
        ["IntoChat.OS.Modules.Devices.IStreamingLocalEngineeringExecutor"] = Workspace,
    };

    // The ratchet: every crossing the graph forbids that exists today, "From -> To" by exact full name. Stage 2 cleared the
    // seven stage 1 pinned; a new one fails NoContextNamesATypeOfAContextAboveIt.
    internal static readonly string[] KnownCrossings = [];

    [Fact]
    public void EachContextIsOneContractsAssembly()
    {
        var byContext = ContractTypes().GroupBy(ContextOf).ToDictionary(group => group.Key!, group => group.Select(type => type.Assembly.GetName().Name).Distinct().ToArray());

        foreach (var (assembly, context) in Assemblies)
        {
            Assert.True(byContext.TryGetValue(context, out var homes), $"{context} has no contract types");
            Assert.Equal([assembly], homes);
        }
    }

    [Fact]
    public void ContextAssembliesReferenceOnlyTheContextsBelowThem()
    {
        var wrong = new List<string>();
        foreach (var assembly in ContextAssemblies())
        {
            var from = Assemblies[assembly.GetName().Name!];
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (Assemblies.TryGetValue(reference.Name!, out var to) && to != from && !Allowed[from].Contains(to, StringComparer.Ordinal))
                {
                    wrong.Add($"{assembly.GetName().Name} references {reference.Name}");
                }
            }
        }

        Assert.True(wrong.Count == 0, "A context assembly references a context the graph does not allow:\n" + string.Join("\n", wrong));
    }

    [Fact]
    public void ContractsProjectReferencesFollowTheContextGraph()
    {
        var wrong = new List<string>();
        foreach (var (name, context) in Assemblies)
        {
            var project = Repository.Projects[name];
            foreach (var include in XDocument.Load(project.Path).Descendants("ProjectReference").Select(element => element.Attribute("Include")!.Value))
            {
                var referenced = Path.GetFileNameWithoutExtension(include);
                if (Assemblies.TryGetValue(referenced, out var to) && to != context && !Allowed[context].Contains(to, StringComparer.Ordinal))
                {
                    wrong.Add($"{name} -> {referenced}");
                }
            }
        }

        Assert.True(wrong.Count == 0, "A Contracts project references a context the graph does not allow:\n" + string.Join("\n", wrong));
    }

    [Fact]
    public void NoContextNamesATypeOfAContextAboveIt()
    {
        var added = Crossings().Except(KnownCrossings, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        Assert.True(added.Length == 0, "A context names a context the graph does not allow (fix the reference; never widen Allowed or the ratchet):\n" + string.Join("\n", added));
    }

    [Fact]
    public void TheKnownCrossingsAreExactlyTheCurrentOnes()
    {
        var gone = KnownCrossings.Except(Crossings(), StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        Assert.True(gone.Length == 0, "Fixed crossings still listed in KnownCrossings (remove them; the ratchet only shrinks):\n" + string.Join("\n", gone));
        Assert.DoesNotContain(KnownCrossings, entry => entry.Contains('*', StringComparison.Ordinal));
    }

    // A type lives in the context its namespace names, unless KeptNamespaces lists it (exactly, and only while it is so).
    [Fact]
    public void EveryContractTypeLivesInTheContextItsNamespaceNames()
    {
        var wrong = new List<string>();
        var types = ContractTypes().Where(type => type.DeclaringType is null).ToArray();
        foreach (var type in types)
        {
            var named = ContextOf(type.Namespace ?? "");
            var home = ContextOf(type);
            if (named is null) { wrong.Add($"{type.FullName}: namespace {type.Namespace} maps to no context"); continue; }
            var expected = KeptNamespaces.TryGetValue(type.FullName!, out var kept) ? kept : named;
            if (home != expected) { wrong.Add($"{type.FullName}: lives in {home}, expected {expected}"); }
        }

        var byName = types.ToDictionary(type => type.FullName!, StringComparer.Ordinal);
        foreach (var (name, context) in KeptNamespaces)
        {
            if (!byName.TryGetValue(name, out var type)) { wrong.Add($"{name} is listed in KeptNamespaces but is not a contract type"); }
            else if (ContextOf(type.Namespace ?? "") == context) { wrong.Add($"{name} is listed in KeptNamespaces but its namespace already names {context}"); }
        }

        Assert.True(wrong.Count == 0, "Contract types outside the context their namespace names:\n" + string.Join("\n", wrong));
    }

    // The shared assembly defines only the sandbox process wire and forwards, exactly, every type ForwardedTypes.txt lists:
    // what it exported before the split.
    [Fact]
    public void TheSharedContractsAssemblyHoldsTheSandboxWireAndForwardsEveryTypeThatLeftIt()
    {
        var shared = Assembly.Load(Shared);
        Assert.All(shared.GetExportedTypes(), type => Assert.True(
            type.Namespace is "IntoChat.OS.Sandbox.Wire" or "IntoChat.OS.Contracts" or "IntoChat.OS.Contracts.Infra",
            $"Unexpected namespace '{type.Namespace}' on '{type.FullName}' in {Shared}."));

        var listed = File.ReadAllLines(Path.Combine(Repository.Projects[Shared].Directory, "ForwardedTypes.txt"))
            .Select(line => line.Trim()).Where(line => line.Length > 0 && !line.StartsWith('#')).Order(StringComparer.Ordinal).ToArray();
        var forwarded = shared.GetForwardedTypes().Where(type => type.DeclaringType is null)
            .Select(type => type.FullName!).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(468, listed.Length);
        Assert.Equal(listed, forwarded);
        Assert.All(listed, name => Assert.Equal(name, Type.GetType($"{name}, {Shared}", throwOnError: true)!.FullName));
    }

    // Stored builds from before #464 name these assemblies; each name resolves to the context that holds its types now.
    [Fact]
    public void ThePreMergeContractAssemblyNamesResolveToTheirContext()
    {
        AssertReplaces("IntoChat.OS.Modules.Workspace.Contracts", "IntoChat.OS.Modules.Catalog.Contracts", "IntoChat.OS.Modules.Shell.Contracts");
        AssertReplaces("IntoChat.OS.Modules.Plugins.Contracts", "IntoChat.OS.Modules.Mcp.Contracts");
        AssertReplaces(Shared);
        // AI and Roslyn are real assemblies by their pre-merge names again.
        Assert.NotNull(Assembly.Load("IntoChat.OS.Modules.AI.Contracts"));
        Assert.NotNull(Assembly.Load("IntoChat.OS.Modules.Roslyn.Contracts"));
    }

    // The walk itself: a nested type and a generic constraint are seen.
    [Fact]
    public void TheWalkSeesNestedTypesAndGenericConstraints()
    {
        Assert.Contains(typeof(Outer.IInner), Named(typeof(UsesNested)));
        Assert.Contains(typeof(Outer.IInner), Named(typeof(Constrained<>)));
        Assert.Contains(typeof(Outer.IInner), Named(typeof(ConstrainedMethod)));
        Assert.Contains(typeof(Outer.IInner), Named(typeof(Outer.IInner.Deeper)));
    }

    private static void AssertReplaces(string assembly, params string[] expected)
    {
        var replaced = Assembly.Load(assembly).GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(attribute => attribute.Key == "DigitalBrain.ReplacesAssembly")
            .Select(attribute => attribute.Value!).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expected.Order(StringComparer.Ordinal).ToArray(), replaced);
    }

    internal static string? ContextOf(Type type)
    {
        var outer = type;
        while (outer.DeclaringType is { } declaring) { outer = declaring; }
        return Assemblies.TryGetValue(outer.Assembly.GetName().Name!, out var context) ? context : null;
    }

    internal static string? ContextOf(string ns)
        => Namespaces.Where(entry => ns == entry.Prefix || ns.StartsWith(entry.Prefix + ".", StringComparison.Ordinal))
            .OrderByDescending(entry => entry.Prefix.Length).Select(entry => entry.Context).FirstOrDefault();

    internal static Assembly[] ContextAssemblies()
        => [.. ProductionArchitecture.Assemblies.Where(assembly => Assemblies.ContainsKey(assembly.GetName().Name!))];

    internal static Type[] ContractTypes() => [.. ContextAssemblies().SelectMany(ContractRing.ContractTypes)];

    // Every forbidden "From -> To" crossing between contract types of two contexts.
    internal static HashSet<string> Crossings()
    {
        var crossings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in ContractTypes())
        {
            if (ContextOf(type) is not { } from) { continue; }
            foreach (var named in Named(type))
            {
                if (ContextOf(named) is { } to && to != from && !Allowed[from].Contains(to, StringComparer.Ordinal))
                {
                    crossings.Add($"{NameOf(type)} -> {NameOf(named)}");
                }
            }
        }

        return crossings;
    }

    private static string NameOf(Type type) => (type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName ?? type.Name;

    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    // Every type a type names in its shape: base type, interfaces, generic arguments and constraints, the declaring type, and
    // the types of its fields, properties, events, method and constructor parameters and returns (generic methods' constraints
    // too). Arrays, by-refs, pointers and constructed generics are unwrapped. Method bodies are covered by the assembly
    // references (ContextAssembliesReferenceOnlyTheContextsBelowThem).
    internal static HashSet<Type> Named(Type type)
    {
        var found = new HashSet<Type>();
        void Add(Type? t)
        {
            if (t is null) { return; }
            if (t.HasElementType) { Add(t.GetElementType()); return; }
            if (t.IsGenericParameter)
            {
                if (found.Add(t)) { foreach (var constraint in t.GetGenericParameterConstraints()) { Add(constraint); } }
                return;
            }

            if (t.IsGenericType && !t.IsGenericTypeDefinition)
            {
                Add(t.GetGenericTypeDefinition());
                foreach (var argument in t.GetGenericArguments()) { Add(argument); }
                return;
            }

            found.Add(t);
        }

        Add(type.BaseType);
        foreach (var contract in type.GetInterfaces()) { Add(contract); }
        foreach (var argument in type.GetGenericArguments()) { Add(argument); }
        Add(type.DeclaringType);
        foreach (var field in type.GetFields(Declared)) { Add(field.FieldType); }
        foreach (var property in type.GetProperties(Declared)) { Add(property.PropertyType); }
        foreach (var evt in type.GetEvents(Declared)) { Add(evt.EventHandlerType); }
        foreach (var ctor in type.GetConstructors(Declared)) { foreach (var parameter in ctor.GetParameters()) { Add(parameter.ParameterType); } }
        foreach (var method in type.GetMethods(Declared))
        {
            Add(method.ReturnType);
            foreach (var parameter in method.GetParameters()) { Add(parameter.ParameterType); }
            foreach (var argument in method.GetGenericArguments()) { Add(argument); }
        }

        found.Remove(type);
        found.RemoveWhere(static t => t.IsGenericParameter);
        return found;
    }

    private sealed class Outer
    {
        public interface IInner
        {
            sealed class Deeper;
        }
    }

    private sealed class UsesNested
    {
        public Outer.IInner? Value { get; set; }
    }

    private sealed class Constrained<T> where T : Outer.IInner;

    private sealed class ConstrainedMethod
    {
        public static void Take<T>() where T : Outer.IInner { }
    }
}
