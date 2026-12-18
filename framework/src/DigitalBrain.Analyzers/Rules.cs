using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers;

// Every id here is listed in AnalyzerReleases.Unshipped.md (RS2008). Attributes are matched by full metadata name only.
internal static class Rules
{
    private const string Category = "DigitalBrain";

    public static readonly DiagnosticDescriptor ModuleShape = new(
        "DB0001", "Module class needs [Module] and a public static ModuleManifest Manifest",
        "'{0}' derives from DigitalBrain.Module and must {1}",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor OrleansOnIdentity = new(
        "DB0003", "Orleans attribute on a DigitalBrain identity type",
        "'{0}' carries the Orleans attribute '{1}'; Orleans attributes belong to the runtime, not to DigitalBrain types",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    // 04-03 (CORE-06): ids DB0013/DB0014 sit after Phase 8's reserved DB0001..DB0012 set.
    public static readonly DiagnosticDescriptor SignalLoop = new(
        "DB0013", "Signal loop inside a Neuron or App",
        "'{0}' loops over a {1} stream; use an [On] reaction and Context.Wires.Ensure",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    // The first rule off by default: consumers opt in with `dotnet_diagnostic.DB0040.severity = warning` in .editorconfig.
    public static readonly DiagnosticDescriptor BareInvariant = new(
        "DB0040", "Bare exception for an invariant inside a neuron or app",
        "'{0}' throws {1} with a message; express the invariant as a Rule and call Check",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: false);

    public static readonly DiagnosticDescriptor SynapseShape = new(
        "DB0041", "Synapse signature outside reaction, view",
        "'{0}' is not a reaction or view synapse: {1}",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor StateLocality = new(
        "DB0042", "Synapse state declared in another assembly",
        "'{0}' uses state '{1}' declared in another assembly; a synapse's state record is declared beside it",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor StatusString = new(
        "DB0043", "Synapse state carries a status-like member",
        "'{0}' carries a status-like member '{1}'; a synapse says no through a gate, not through state",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NoOnInSynapseAssembly = new(
        "DB0044", "[On] reaction in a synapse assembly",
        "'{0}' is an [On] reaction in a synapse assembly; write it as a [Synapse] function",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    // The synapse host refuses a build that references the same list (BannedApis), so skipping this analyzer does not get a build in.
    public static readonly DiagnosticDescriptor BannedApi = new(
        "DB0045", "Banned API in a synapse assembly",
        "'{0}' is banned in a synapse assembly (no network, disk, processes, environment, reflection, native code, dynamic or thread pool); reach the outside through a typed contract",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    // On Orleans a neuron runs on its activation's scheduler; ConfigureAwait(false) moves the rest of the method to the thread pool,
    // where it runs beside an interleaving call, an Admit or a state inspection of the same activation.
    public static readonly DiagnosticDescriptor TurnContinuation = new(
        "DB0050", "ConfigureAwait(false) inside a neuron turn",
        "'{0}' leaves the neuron's turn with ConfigureAwait(false); await on the turn (a bare await or ConfigureAwait(true))",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DirectNullLogger = new(
        "DB0030", "Direct NullLogger usage drops production telemetry",
        "'{0}' logs directly to NullLogger or hardcodes a NullLogger member; inject ILogger<T> via DI (use 'logger ?? NullLogger<T>.Instance' only as an optional fallback)",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ShareableContract = new(
        "DB0031", "Cross-brain contract interface requires [Shareable]",
        "Contract interface or member '{0}' violates [Shareable] contract rules",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ReentrancyJustification = new(
        "DB0032", "Neuron reentrancy requires explicit Justification",
        "Neuron class '{0}' is marked [Reentrant] without a Justification of at least 10 characters explaining why concurrent turn interleaving is safe",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor CallCycle = new(
        "DB0033", "Synchronous contract call cycle detected",
        "Synchronous contract invocation cycle detected: {0}. Blocking calls across turns will cause actor deadlocks; use asynchronous signals or [OneWayCall].",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true,
        customTags: [WellKnownDiagnosticTags.CompilationEnd]);

    public static readonly DiagnosticDescriptor BrainGetContract = new(
        "DB0034", "IBrain.Get<T> and IBrain.On<T> require valid contract or signal types",
        "'{0}' passes invalid type argument '{1}' to 'IBrain.{2}': {3}",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor CustodyAndStatePath = new(
        "DB0052", "Raw KeyFileMachineKeyProtector or unguarded temporary path in custody or secret sealer",
        "'{0}' {1}",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ContextBoundary = new(
        "DB0053", "Context names an implementation type of a context the DAG does not allow",
        "'{0}' names '{2}' from context '{1}'; cross a context boundary through a */Contracts assembly or a [Signal], never another Contexts/<Name> implementation",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ZeroComments = new(
        "DB0060", "Hand-written comments are disallowed",
        "Remove comment in '{0}'; express intent through clear names, types, and .spec.md files",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor FileLength = new(
        "DB0061", "Source file exceeds 250 lines",
        "File '{0}' has {1} lines, exceeding the 250-line limit",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MethodLength = new(
        "DB0062", "Method exceeds 30 lines",
        "'{0}' spans {1} lines, exceeding the 30-line limit",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor SealedTestClass = new(
        "DB0063", "Test class must be sealed",
        "Test class '{0}' contains [Fact] or [Theory] methods and must be declared sealed",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor SuppressionAndEmptyCatch = new(
        "DB0064", "Pragma warning disable or empty catch block",
        "Remove '{0}'; do not suppress warnings with #pragma or leave catch blocks empty",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public const string SignalType = "DigitalBrain.Signal";
    public const string NeuronType = "DigitalBrain.Neurons.Neuron";
    public const string OnAttribute = "DigitalBrain.Neurons.OnAttribute";
    public const string TurnBoundAttribute = "DigitalBrain.Kernel.TurnBoundAttribute";
    public const string ModuleAttribute = "DigitalBrain.Modules.ModuleAttribute";
    public const string ModuleType = "DigitalBrain.Modules.Module";
    public const string ManifestType = "DigitalBrain.Modules.ModuleManifest";
    public const string SynapseAttribute = "DigitalBrain.SynapseAttribute";
    public const string StateAttribute = "DigitalBrain.StateAttribute";
    public const string CapabilityAttribute = "DigitalBrain.CapabilityAttribute";
    public const string TickType = "DigitalBrain.Time.Tick";

    // Deliberate copy of DigitalBrain.SynapseReasons (the analyzer package cannot reference the core); the facts on both sides assert the same strings.
    public static class SynapseReasons
    {
        public const string GateNeedsSignal = "gate needs a signal";
        public const string AtMostOneSignal = "at most one signal";
        public const string StateRecord = "state record";
        public const string ViewTakesOnlyState = "view takes only the state";
        public const string PublicStatic = "public static";
        public const string UnknownParameter = "not a signal, the state or CancellationToken";
        public const string SignalFitsParameter = "declared signal type must be assignable to the signal parameter";
        public const string Schedule = "schedule";
        public const string EveryNeedsTick = "every needs a Tick reaction";
        public const string AliasNeedsEnvelope = "alias reaction takes a SignalEnvelope, not a signal type";
        public const string AnswerNeedsAnswered = "Answer parameter needs a synchronous reaction to Answered";
    }

    public static readonly ImmutableHashSet<string> IdentityAttributes = ImmutableHashSet.Create(
        "DigitalBrain.Neurons.NeuronAttribute", "DigitalBrain.NeuronAttribute",
        "DigitalBrain.SignalAttribute",
        "DigitalBrain.Modules.ModuleAttribute", "DigitalBrain.ModuleAttribute");

    public static readonly ImmutableHashSet<string> SchedulingAttributes = ImmutableHashSet.Create(
        "DigitalBrain.Contracts.ReadOnlyCallAttribute", "DigitalBrain.ReadOnlyCallAttribute",
        "DigitalBrain.Contracts.OneWayCallAttribute", "DigitalBrain.OneWayCallAttribute",
        "DigitalBrain.Contracts.InterleavesAttribute", "DigitalBrain.InterleavesAttribute",
        "DigitalBrain.Neurons.InterleavesWhenAttribute", "DigitalBrain.InterleavesWhenAttribute",
        "DigitalBrain.Contracts.CallTimeoutAttribute", "DigitalBrain.CallTimeoutAttribute",
        "DigitalBrain.Neurons.ReentrantAttribute", "DigitalBrain.ReentrantAttribute");

    public static string FullName(INamedTypeSymbol? type)
    {
        if (type is null) { return string.Empty; }
        return type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() + "." + type.MetadataName : type.MetadataName;
    }

    public static bool DerivesFrom(INamedTypeSymbol type, string fullName)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            var name = FullName(current);
            if (name == fullName || name == fullName + "`1"
                || (fullName.StartsWith("DigitalBrain.", System.StringComparison.Ordinal)
                    && (name == "DigitalBrain." + fullName.Substring(fullName.LastIndexOf('.') + 1)
                        || name == "DigitalBrain." + fullName.Substring(fullName.LastIndexOf('.') + 1) + "`1")))
            {
                return true;
            }
        }
        return false;
    }

    public static bool IsOrDerivesFrom(ITypeSymbol? type, string fullName)
    {
        for (var current = type as INamedTypeSymbol; current is not null; current = current.BaseType)
        {
            var name = FullName(current.OriginalDefinition);
            if (name == fullName || name == fullName + "`1"
                || (fullName.StartsWith("DigitalBrain.", System.StringComparison.Ordinal)
                    && (name == "DigitalBrain." + fullName.Substring(fullName.LastIndexOf('.') + 1)
                        || name == "DigitalBrain." + fullName.Substring(fullName.LastIndexOf('.') + 1) + "`1")))
            {
                return true;
            }
        }
        return false;
    }

    public static bool Has(ISymbol symbol, string attribute)
    {
        foreach (var data in symbol.GetAttributes())
        {
            var name = FullName(data.AttributeClass);
            if (name == attribute || (attribute.StartsWith("DigitalBrain.", System.StringComparison.Ordinal) && name == "DigitalBrain." + attribute.Substring(attribute.LastIndexOf('.') + 1))) { return true; }
        }
        return false;
    }

    public static Location LocationOf(AttributeData data, ISymbol fallback)
        => data.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? fallback.Locations[0];

    public static bool IsOrleans(INamedTypeSymbol? attribute)
    {
        var ns = attribute?.ContainingNamespace;
        if (ns is null || ns.IsGlobalNamespace) { return false; }
        while (!ns.ContainingNamespace.IsGlobalNamespace) { ns = ns.ContainingNamespace; }
        return ns.Name == "Orleans";
    }
}
