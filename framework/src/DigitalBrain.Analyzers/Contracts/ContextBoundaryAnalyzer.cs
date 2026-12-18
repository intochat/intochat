using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Contracts;

/// <summary>
/// DB0053: enforces the bounded-context dependency DAG inside the one OS Core implementation assembly.
/// A file under <c>Contexts/&lt;A&gt;/</c> may name an implementation type declared under <c>Contexts/&lt;B&gt;/</c>
/// only when B appears on A's allowed list (Infrastructure, Identity, Roslyn, Mesh, ComputeFabric lowest; AI to
/// Identity; Plugins to AI and Identity; Workspace to AI, Plugins, Roslyn, Identity, Mesh). Types from other assemblies
/// (the script-facing <c>*/Contracts</c> SDKs) and <c>[Signal]</c> records (the cross-context event vocabulary)
/// are always allowed; a missing context segment in a path opts the file out.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ContextBoundaryAnalyzer : DiagnosticAnalyzer
{
    private const string ContextsSegment = "/Contexts/";

    // Infrastructure is the platform layer every context stands on (process execution, storage, devices, datastores);
    // it is lowest in the DAG and names no other context.
    private static readonly ImmutableHashSet<string> Infrastructure = ImmutableHashSet.Create<string>(StringComparer.Ordinal, "Infrastructure");
    private static readonly ImmutableHashSet<string> Lowest = ImmutableHashSet.Create<string>(StringComparer.Ordinal, "Infrastructure", "Identity", "Roslyn", "Mesh", "ComputeFabric");

    private static readonly ImmutableDictionary<string, ImmutableHashSet<string>> Allowed = ImmutableDictionary.CreateRange(StringComparer.Ordinal, new[]
    {
        new KeyValuePair<string, ImmutableHashSet<string>>("Infrastructure", ImmutableHashSet.Create<string>(StringComparer.Ordinal)),
        new KeyValuePair<string, ImmutableHashSet<string>>("Identity", Infrastructure),
        new KeyValuePair<string, ImmutableHashSet<string>>("Release", Infrastructure),
        new KeyValuePair<string, ImmutableHashSet<string>>("Roslyn", Lowest),
        new KeyValuePair<string, ImmutableHashSet<string>>("Mesh", Lowest),
        new KeyValuePair<string, ImmutableHashSet<string>>("ComputeFabric", Lowest),
        new KeyValuePair<string, ImmutableHashSet<string>>("AI", Lowest.Add("Identity")),
        new KeyValuePair<string, ImmutableHashSet<string>>("Plugins", Lowest.Add("AI")),
        new KeyValuePair<string, ImmutableHashSet<string>>("Workspace", Lowest.Add("AI").Add("Plugins")),
    });

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.ContextBoundary);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeIdentifier, SyntaxKind.IdentifierName);
        context.RegisterSyntaxNodeAction(AnalyzeGenericName, SyntaxKind.GenericName);
    }

    private static void AnalyzeIdentifier(SyntaxNodeAnalysisContext context)
        => Analyze(context, (IdentifierNameSyntax)context.Node);

    private static void AnalyzeGenericName(SyntaxNodeAnalysisContext context)
        => Analyze(context, (GenericNameSyntax)context.Node);

    private static void Analyze(SyntaxNodeAnalysisContext context, SimpleNameSyntax node)
    {
        if (ContextOfPath(node.SyntaxTree.FilePath) is not { } from) { return; }

        if (node.Parent is MemberAccessExpressionSyntax { Expression: ObjectCreationExpressionSyntax } ma && ma.Name == node) { return; }

        if (context.SemanticModel.GetSymbolInfo(node, context.CancellationToken).Symbol is not { } symbol) { return; }

        var target = symbol as INamedTypeSymbol ?? symbol.ContainingType;
        if (target is null || target.TypeKind is TypeKind.TypeParameter or TypeKind.Error) { return; }

        // Metadata types (the */Contracts SDK assemblies, DigitalBrain, BCL) are not Core context implementations.
        if (!SymbolEqualityComparer.Default.Equals(target.ContainingAssembly, context.Compilation.Assembly)) { return; }

        // The build-generated catalogs and module initializers belong to no context; a [Signal] is the
        // cross-context event vocabulary and stays allowed.
        if (IsSignal(target)) { return; }

        if (ContextOfSymbol(target) is not { } to || to == from) { return; }

        if (!Allowed.TryGetValue(from, out var allowed) || allowed.Contains(to)) { return; }

        context.ReportDiagnostic(Diagnostic.Create(
            Rules.ContextBoundary,
            node.GetLocation(),
            from,
            to,
            target.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
    }

    private static bool IsSignal(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var name = Rules.FullName(current);
            if (name == "DigitalBrain.Signal" || name == "DigitalBrain.Signal`1") { return true; }
        }

        return Rules.Has(type, "DigitalBrain.SignalAttribute");
    }

    private static string? ContextOfSymbol(INamedTypeSymbol type)
    {
        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            if (ContextOfPath(reference.SyntaxTree.FilePath) is { } context) { return context; }
        }

        return null;
    }

    // The context named by the first "Contexts/<Name>/" segment of a normalized source path, if any.
    internal static string? ContextOfPath(string? path)
    {
        if (string.IsNullOrEmpty(path)) { return null; }
        var normalized = path!.Replace('\\', '/');
        int start;
        if (normalized.StartsWith("Contexts/", StringComparison.OrdinalIgnoreCase))
        {
            start = "Contexts/".Length;
        }
        else
        {
            var index = normalized.IndexOf(ContextsSegment, StringComparison.OrdinalIgnoreCase);
            if (index < 0) { return null; }
            start = index + ContextsSegment.Length;
        }
        var end = normalized.IndexOf('/', start);
        if (end <= start) { return null; }
        return normalized.Substring(start, end - start);
    }

    internal static bool IsAllowed(string from, string to)
        => Allowed.TryGetValue(from, out var allowed) && allowed.Contains(to);
}
