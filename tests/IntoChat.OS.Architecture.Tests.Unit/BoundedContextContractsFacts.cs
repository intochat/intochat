using System.Reflection;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Architecture.Tests.Unit;

// #642 Pillar 3, stage 1: the contracts fold into five bounded contexts (AI, Workspace, Roslyn, Plugins, Identity). Inside
// IntoChat.OS.Contracts each context is a folder; Identity, the device contracts of AI and the plugins are their own Contracts
// assemblies. A context names only the contexts below it; the crossings that remain are pinned by name and may only shrink.
// The shared kernel (IntoChat.OS, DigitalBrain) and the sandbox process wire stay outside the five.
public sealed partial class BoundedContextContractsFacts
{
    internal const string AI = "AI", Workspace = "Workspace", Roslyn = "Roslyn", Plugins = "Plugins", Identity = "Identity", SandboxWire = "SandboxWire";

    // The contract assemblies the five contexts live in.
    internal static readonly string[] ContextAssemblies =
    [
        "IntoChat.OS.Contracts",
        "IntoChat.OS.Modules.AI.Contracts",
        "IntoChat.OS.Modules.Identity.Contracts",
        "IntoChat.OS.Modules.Plugins.Contracts",
    ];

    // Namespace prefix -> context; the longest prefix wins, matched on whole namespace segments.
    internal static readonly (string Prefix, string Context)[] Map =
    [
        ("IntoChat.OS.Modules.AI", AI), ("IntoChat.OS.Modules.Devices", AI),
        ("IntoChat.OS.Modules.Apps", Workspace), ("IntoChat.OS.Modules.Flutter", Workspace),
        ("IntoChat.OS.Modules.Microsoft.Roslyn", Roslyn),
        ("IntoChat.OS.Modules.Mcp", Plugins), ("IntoChat.OS.Modules.Tools", Plugins),
        ("IntoChat.OS.Modules.Microsoft.GitHub", Plugins), ("IntoChat.OS.Modules.Microsoft.Playwright", Plugins),
        ("IntoChat.OS.Modules.Salesforce", Plugins), ("IntoChat.OS.Modules.Google", Plugins),
        ("IntoChat.OS.Modules.Web", Plugins), ("IntoChat.OS.Modules.ArtCraft", Plugins),
        ("IntoChat.Muncly", Plugins), ("IntoChat.Treg", Plugins),
        ("IntoChat.OS.Modules.Identity.Contracts", Identity),
        ("IntoChat.OS.Sandbox.Wire", SandboxWire),
    ];

    // The folders of IntoChat.OS.Contracts and the context each one holds.
    internal static readonly Dictionary<string, string> Folders = new(StringComparer.Ordinal)
    {
        ["AI"] = AI,
        ["Workspace"] = Workspace,
        ["Roslyn"] = Roslyn,
        ["Plugins"] = Plugins,
        ["Sandbox"] = SandboxWire,
    };

    // Types whose home is a context other than their namespace's: they moved (M9, M10) but keep their namespace, which is their
    // wire identity. Exact names; the files that hold them are the only ones whose namespace may differ from their folder.
    internal static readonly Dictionary<string, string> Homes = new(StringComparer.Ordinal)
    {
        ["IntoChat.OS.Modules.Flutter.Conversations.EntryId"] = AI,
        ["IntoChat.OS.Modules.Flutter.Conversations.EntryIdJsonConverter"] = AI,
        ["IntoChat.OS.Modules.Apps.BotMemoryScope"] = AI,
    };

    internal static readonly string[] HomedFiles = ["AI/Memory/EntryId.cs", "AI/Memory/BotMemoryScope.cs"];

    internal static readonly Dictionary<string, string[]> Allowed = new(StringComparer.Ordinal)
    {
        [Identity] = [],
        [Roslyn] = [],
        [AI] = [Identity],
        [Plugins] = [AI, Identity],
        [Workspace] = [AI, Plugins, Roslyn, Identity],
        [SandboxWire] = [],
    };

    // The ratchet: every crossing the graph forbids that exists today, "From -> To" by exact full name. A new crossing fails
    // NoContextReachesIntoAContextAboveIt; a fixed one left listed fails TheKnownCrossingsAreExactlyTheCurrentOnes, so this
    // list only shrinks. Stage 2 moves the engineering-routing contracts into Workspace and empties it.
    internal static readonly string[] KnownCrossings =
    [
        // AI conversation migration hands back Workspace conversation entries.
        "IntoChat.OS.Modules.AI.Conversations.ConversationMigrationResult -> IntoChat.OS.Modules.Flutter.Conversations.ConversationEntry",
        // Paired-PC engineering routing (Q4: moves into Workspace in stage 2), and the device JSON contexts that list its types.
        "IntoChat.OS.Modules.Devices.ConnectedEngineeringRequest -> IntoChat.OS.Modules.Apps.Flows.EngineeringHarnessKind",
        "IntoChat.OS.Modules.Devices.ConnectedEngineeringResponse -> IntoChat.OS.Modules.Apps.Flows.EngineerVerificationReceipt",
        "IntoChat.OS.Modules.Devices.DevicesJson -> IntoChat.OS.Modules.Apps.Flows.EngineerVerificationReceipt",
        "IntoChat.OS.Modules.Devices.DevicesJson -> IntoChat.OS.Modules.Apps.Flows.EngineeringHarnessKind",
        "IntoChat.OS.Modules.Devices.Link.DeviceWireJson -> IntoChat.OS.Modules.Apps.Flows.EngineerVerificationReceipt",
        "IntoChat.OS.Modules.Devices.Link.DeviceWireJson -> IntoChat.OS.Modules.Apps.Flows.EngineeringHarnessKind",
    ];

    [Fact]
    public void EveryContractFileLivesInItsContextFolder()
    {
        var root = Repository.Projects["IntoChat.OS.Contracts"].Directory;
        var wrong = new List<string>();
        foreach (var file in Repository.SourceFiles(root, "*.cs"))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            var folder = relative.Split('/')[0];
            if (!Folders.TryGetValue(folder, out var context))
            {
                wrong.Add($"{relative}: '{folder}' is not a context folder ({string.Join(", ", Folders.Keys)})");
                continue;
            }

            var ns = NamespaceOf(File.ReadAllText(file));
            var named = ns is null ? null : ContextOf(ns);
            if (named != context && !HomedFiles.Contains(relative, StringComparer.Ordinal))
            {
                wrong.Add($"{relative}: namespace {ns ?? "(none)"} belongs to {named ?? "no context"}, the folder to {context}");
            }
        }

        Assert.True(wrong.Count == 0, "Contract files outside their context folder:\n" + string.Join("\n", wrong));
        Assert.All(HomedFiles, homed => Assert.True(File.Exists(Path.Combine(root, homed)), $"{homed} is listed in HomedFiles but does not exist"));
    }

    [Fact]
    public void EveryContractNamespaceBelongsToAContext()
    {
        var unmapped = ContractTypes().Select(type => type.Namespace ?? "(global)").Distinct(StringComparer.Ordinal)
            .Where(ns => ContextOf(ns) is null).Order(StringComparer.Ordinal).ToArray();

        Assert.True(unmapped.Length == 0, "Contract namespaces that map to no context (add them to Map):\n" + string.Join("\n", unmapped));
    }

    [Fact]
    public void EveryHomeNamesAContractTypeOfThatContext()
    {
        var types = ContractTypes().ToDictionary(type => type.FullName!, StringComparer.Ordinal);
        Assert.All(Homes, home => Assert.True(types.ContainsKey(home.Key), $"{home.Key} is listed in Homes but is not a contract type"));
    }

    [Fact]
    public void NoContextReachesIntoAContextAboveIt()
    {
        var added = Crossings().Except(KnownCrossings, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        Assert.True(added.Length == 0, "A context names a context the graph does not allow (fix the reference; never widen Allowed or the ratchet):\n" + string.Join("\n", added));
    }

    [Fact]
    public void TheKnownCrossingsAreExactlyTheCurrentOnes()
    {
        var current = Crossings();
        var gone = KnownCrossings.Except(current, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        Assert.True(gone.Length == 0, "Fixed crossings still listed in KnownCrossings (remove them; the ratchet only shrinks):\n" + string.Join("\n", gone));
        Assert.Equal(KnownCrossings.Length, KnownCrossings.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(KnownCrossings, entry => entry.Contains('*', StringComparison.Ordinal));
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

    internal static string? ContextOf(Type type)
    {
        var outer = type;
        while (outer.DeclaringType is { } declaring) { outer = declaring; }
        if (!ContextAssemblies.Contains(outer.Assembly.GetName().Name, StringComparer.Ordinal)) { return null; }
        return Homes.TryGetValue(outer.FullName!, out var home) ? home : ContextOf(outer.Namespace ?? "");
    }

    internal static string? ContextOf(string ns)
        => Map.Where(entry => ns == entry.Prefix || ns.StartsWith(entry.Prefix + ".", StringComparison.Ordinal))
            .OrderByDescending(entry => entry.Prefix.Length).Select(entry => entry.Context).FirstOrDefault();

    internal static Type[] ContractTypes()
        => [.. ProductionArchitecture.Assemblies
            .Where(assembly => ContextAssemblies.Contains(assembly.GetName().Name, StringComparer.Ordinal))
            .SelectMany(ContractRing.ContractTypes)];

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
    // too). Arrays, by-refs, pointers and constructed generics are unwrapped.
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

    private static string? NamespaceOf(string source) => NamespaceLine().Match(source) is { Success: true } match ? match.Groups[1].Value : null;

    [GeneratedRegex(@"^namespace\s+([\w.]+)", RegexOptions.Multiline)]
    private static partial Regex NamespaceLine();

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
