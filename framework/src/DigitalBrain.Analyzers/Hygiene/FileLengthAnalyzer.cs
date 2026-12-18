using System.Collections.Immutable;
using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DigitalBrain.Analyzers.Hygiene;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FileLengthAnalyzer : DiagnosticAnalyzer
{
    private const int MaxLines = 250;

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.FileLength);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(AnalyzeTree);
    }

    private static void AnalyzeTree(SyntaxTreeAnalysisContext context)
    {
        var path = context.Tree.FilePath;
        if (GeneratedFileFilter.IsGeneratedPath(path))
        {
            return;
        }

        var text = context.Tree.GetText(context.CancellationToken);
        var count = text.Lines.Count;
        if (count <= MaxLines)
        {
            return;
        }

        var fileName = string.IsNullOrEmpty(path) ? "source" : Path.GetFileName(path);
        var location = Location.Create(context.Tree, new TextSpan(0, 0));
        context.ReportDiagnostic(Diagnostic.Create(Rules.FileLength, location, fileName, count));
    }
}
