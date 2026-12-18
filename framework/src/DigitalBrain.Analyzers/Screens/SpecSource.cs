using System;
using System.IO;
using System.Threading;
using DigitalBrain.Screens;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DigitalBrain.Analyzers.Screens;

internal static class SpecSource
{
    public static string? Find(INamedTypeSymbol type, AnalyzerOptions options, CancellationToken cancellation)
    {
        foreach (var file in options.AdditionalFiles)
        {
            if (!IsSpecFileOf(type, file.Path)) { continue; }
            var text = file.GetText(cancellation);
            return text is null ? string.Empty : Read(text);
        }
        return null;
    }

    private static string Read(SourceText text)
        => text.Length > SpecComment.MaxLength + 1 ? text.ToString(new TextSpan(0, SpecComment.MaxLength + 1)) : text.ToString();

    private static bool IsSpecFileOf(INamedTypeSymbol type, string path)
    {
        var name = Path.GetFileName(path);
        if (string.Equals(name, type.Name + ".spec.md", StringComparison.OrdinalIgnoreCase)) { return true; }
        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            var source = reference.SyntaxTree.FilePath;
            if (string.IsNullOrEmpty(source)) { continue; }
            if (string.Equals(name, Path.GetFileNameWithoutExtension(source) + ".spec.md", StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetDirectoryName(path), Path.GetDirectoryName(source), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
