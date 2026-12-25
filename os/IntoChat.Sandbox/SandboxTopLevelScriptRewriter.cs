using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.Sandbox;

/// <summary>
/// Wraps top-level reactive C# behavior scripts (e.g. <c>await foreach (var ev in Brain.On&lt;T&gt;(ct: ct))</c>)
/// into a standard library class <c>CompiledBehaviorEntry.ExecuteAsync(IBrain Brain, CancellationToken ct)</c>
/// so Roslyn can emit a <see cref="OutputKind.DynamicallyLinkedLibrary"/> <c>.pe</c> without CS8805.
/// </summary>
internal static class SandboxTopLevelScriptRewriter
{
    public static SyntaxTree WrapIfTopLevel(SyntaxTree tree, CSharpParseOptions parseOptions)
    {
        if (tree.GetRoot() is not CompilationUnitSyntax root) { return tree; }
        var globals = root.Members.OfType<GlobalStatementSyntax>().ToArray();
        if (globals.Length == 0) { return tree; }

        var sb = new StringBuilder();
        foreach (var u in root.Usings)
        {
            sb.AppendLine(u.ToFullString().Trim());
        }

        sb.AppendLine("public static class CompiledBehaviorEntry");
        sb.AppendLine("{");
        sb.AppendLine("    public static async System.Threading.Tasks.Task ExecuteAsync(DigitalBrain.IBrain Brain, System.Threading.CancellationToken ct)");
        sb.AppendLine("    {");
        foreach (var g in globals)
        {
            sb.AppendLine(g.ToFullString());
        }

        sb.AppendLine("        await System.Threading.Tasks.Task.CompletedTask;");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        return CSharpSyntaxTree.ParseText(sb.ToString(), parseOptions, path: tree.FilePath);
    }
}
