using DigitalBrain.Analyzers.CodeFixes;
using DigitalBrain.Analyzers.Screens;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeAnalysis.Text;

namespace DigitalBrain.Analyzers.Tests.Unit.Screens;

public sealed class UntypedJsonAnalyzerFacts
{
    [Fact]
    public async Task Untyped_json_in_screen_reports_DB0025_while_typed_records_pass()
    {
        await Hand_written_json_in_screen_reports_DB0025();
        await Typed_records_in_screen_report_nothing();
    }

    private static Task Hand_written_json_in_screen_reports_DB0025() => Verify<UntypedJsonAnalyzer>.Diagnostics("""
        using System.Text.Json;
        using System.Text.Json.Nodes;
        using DigitalBrain;
        using DigitalBrain.UI;
        public sealed class SState { }
        public sealed class S : Screen<SState>
        {
            protected override View Render(SState state) => new("S", 1);
            public string Anonymous(int n) => {|DB0025:JsonSerializer.Serialize(new { Count = n })|};
            public string Boxed(object o) => {|DB0025:JsonSerializer.Serialize(o)|};
            public string? Node(string s) => {|DB0025:JsonNode.Parse(s)|}?["a"]?.ToString();
            public JsonObject Created() => {|DB0025:new JsonObject()|};
            public int Document(string s) { using var d = {|DB0025:JsonDocument.Parse(s)|}; return 1; }
            public string Built(string v) => {|DB0025:"{\"name\":\"" + v + "\"}"|};
            public string Interpolated(string v) => {|DB0025:$"{{\"name\":\"{v}\"}}"|};
        }
        """);

    private static Task Typed_records_in_screen_report_nothing() => Verify<UntypedJsonAnalyzer>.Diagnostics("""
        using System.Text.Json;
        using DigitalBrain;
        using DigitalBrain.UI;
        public sealed record Payload(int Count);
        public sealed class SState { }
        public sealed class S : Screen<SState>
        {
            protected override View Render(SState state) => new("S", 1);
            public string Typed(int n) => JsonSerializer.Serialize(new Payload(n));
            public Payload? Back(string s) => JsonSerializer.Deserialize<Payload>(s);
            public string Plain(string v) => "name: " + v;
        }
        public sealed class Helper { public string? Node(string s) => System.Text.Json.Nodes.JsonNode.Parse(s)?.ToString(); }
        """);
}

public sealed class SpecCommentAnalyzerFacts
{
    [Fact]
    public async Task Spec_comment_analyzer_enforces_DB0027()
    {
        await Screen_without_spec_file_reports_DB0027();
        await Screen_with_leading_comment_only_reports_DB0027();
        await Screen_with_spec_md_additional_file_reports_nothing();
    }

    private static Task Screen_without_spec_file_reports_DB0027() => Verify<SpecCommentAnalyzer>.Diagnostics("""
        using DigitalBrain;
        using DigitalBrain.UI;
        public sealed class SState { }
        public sealed class {|DB0027:S|} : Screen<SState>
        {
            protected override View Render(SState state) => new("S", 1);
        }
        """);

    private static Task Screen_with_leading_comment_only_reports_DB0027() => Verify<SpecCommentAnalyzer>.Diagnostics("""
        /*
        # Legacy
        Role: Example
        Shipped: true
        */
        using DigitalBrain;
        using DigitalBrain.UI;
        public sealed class LegacyState { }
        public sealed class {|DB0027:Legacy|} : Screen<LegacyState>
        {
            protected override View Render(LegacyState state) => new("Legacy", 1);
        }
        """);

    private static Task Screen_with_spec_md_additional_file_reports_nothing()
    {
        var test = Verify<SpecCommentAnalyzer>.Create("""
            using DigitalBrain;
            using DigitalBrain.UI;
            public sealed class CalculatorState { }
            public sealed class Calculator : Screen<CalculatorState>
            {
                protected override View Render(CalculatorState state) => new("Calculator", 1);
            }
            """);
        test.TestState.AdditionalFiles.Add(("Calculator.spec.md", """
            # Calculator
            Role: Example
            Shipped: true
            A calculator.
            """));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task SpecCommentFix_scaffolds_spec_md_additional_document()
    {
        var ct = TestContext.Current.CancellationToken;
        var document = await CreateSpecFixDocumentAsync(ct);
        var compilation = (await document.Project.GetCompilationAsync(ct))!;
        var diagnostics = await compilation.WithAnalyzers([new SpecCommentAnalyzer()]).GetAnalyzerDiagnosticsAsync(ct);
        var diagnostic = Assert.Single(diagnostics);
        var actions = new List<CodeAction>();
        await new SpecCommentFix().RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (a, _) => actions.Add(a), ct));
        var operations = await Assert.Single(actions).GetOperationsAsync(ct);
        var updatedProject = operations.OfType<ApplyChangesOperation>().Single().ChangedSolution.GetProject(document.Project.Id)!;
        var specDoc = Assert.Single(updatedProject.AdditionalDocuments);
        Assert.Equal("NotesScreen.spec.md", specDoc.Name);
        var text = (await specDoc.GetTextAsync(ct)).ToString();
        Assert.Contains("# NotesScreen", text, StringComparison.Ordinal);
        Assert.Contains("Operations: open", text, StringComparison.Ordinal);
    }

    private static async Task<Document> CreateSpecFixDocumentAsync(CancellationToken ct)
    {
        var references = await ReferenceAssemblies.Net.Net80.ResolveAsync(LanguageNames.CSharp, ct);
        var workspace = new AdhocWorkspace();
        var project = workspace.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Default, "App", "App", LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
            metadataReferences: references));
        project = project.AddDocument("Stubs.cs", SourceText.From(Verify<SpecCommentAnalyzer>.Stubs)).Project;
        return project.AddDocument("NotesScreen.cs", SourceText.From("""
            using System.Threading.Tasks;
            using DigitalBrain;
            using DigitalBrain.UI;
            public sealed class NotesState { }
            public sealed class NotesScreen : Screen<NotesState>
            {
                protected override View Render(NotesState state) => new("Notes", 1);
                [On]
                public Task Open() => Task.CompletedTask;
            }
            """));
    }
}

public sealed class SuppressionAnalyzerFacts
{
    private static Task Run(string source)
    {
        var test = Verify<SuppressionAnalyzer>.Create(source);
        test.TestBehaviors |= TestBehaviors.SkipSuppressionCheck;
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Suppression_analyzer_enforces_DB0028_in_screen_files_only()
    {
        await Suppression_in_screen_file_reports_DB0028();
        await Suppression_in_non_screen_file_reports_nothing();
    }

    private static Task Suppression_in_screen_file_reports_DB0028() => Run("""
        using System.Diagnostics.CodeAnalysis;
        using DigitalBrain;
        using DigitalBrain.UI;
        public sealed class SState { }
        public sealed class S : Screen<SState>
        {
            protected override View Render(SState state) => new("S", 1);
            {|DB0028:#pragma warning disable DB0022|}
            public void M() { }
            {|DB0028:#pragma warning restore DB0022|}
            [{|DB0028:SuppressMessage("DigitalBrain.Screens", "DB0022")|}] public void M1() { }
        }
        """);

    private static Task Suppression_in_non_screen_file_reports_nothing() => Run("""
        using System.Diagnostics.CodeAnalysis;
        public sealed class Helper
        {
            #pragma warning disable DB0022
            public void M() { }
            #pragma warning restore DB0022
            [SuppressMessage("DigitalBrain.Screens", "DB0022")] public void M1() { }
        }
        """);
}
