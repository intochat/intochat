using System;
using Microsoft.CodeAnalysis;

namespace IntoChat.OS.Generators.Analyzers;

internal static class RepoHygieneDescriptors
{
    public static readonly DiagnosticDescriptor CustodySafety = new(
        "DB0052",
        "Custody safety violation",
        "{0}",
        "Security",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ZeroComments = new(
        "DB0060",
        "Comments are disallowed",
        "Remove comment from '{0}'; express intent through clear names and structure",
        "Hygiene",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor FileLength = new(
        "DB0061",
        "Source file exceeds maximum length",
        "File '{0}' has {1} lines; split it to stay at or below 250 lines",
        "Hygiene",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MethodLength = new(
        "DB0062",
        "Method exceeds maximum length",
        "Member '{0}' has {1} lines; keep methods at or below 30 lines",
        "Hygiene",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor SealedTestClass = new(
        "DB0063",
        "Test class must be sealed",
        "Test class '{0}' must be declared sealed",
        "Hygiene",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor SuppressionAndEmptyCatch = new(
        "DB0064",
        "Warning suppression and empty catch blocks are disallowed",
        "Remove '{0}'; fix the underlying issue or handle the exception explicitly",
        "Hygiene",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MissingModuleDeclaration = new(
        "DB0065",
        "Module assembly requires an IModule declaration",
        "Module assembly '{0}' declares [Neuron] or [Screen] types without a [Module] IModule class",
        "Architecture",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicateModuleDeclaration = new(
        "DB0066",
        "Module assembly declares multiple IModule classes",
        "Module assembly '{0}' declares multiple [Module] classes ({1}); declare a single [Module] partial class : IModule per module assembly",
        "Architecture",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static bool IsGeneratedPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        var normalized = path!.Replace('\\', '/');
        if (normalized.IndexOf("/obj/", StringComparison.OrdinalIgnoreCase) >= 0
            || normalized.StartsWith("obj/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return normalized.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".feature.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".AssemblyAttributes.cs", StringComparison.OrdinalIgnoreCase);
    }
}
