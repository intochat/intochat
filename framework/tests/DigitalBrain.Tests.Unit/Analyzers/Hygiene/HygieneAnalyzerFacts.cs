using System.Linq;
using System.Threading.Tasks;
using DigitalBrain.Analyzers.Hygiene;
using Microsoft.CodeAnalysis.Testing;
using Xunit;

namespace DigitalBrain.Analyzers.Tests.Unit.Hygiene;

public sealed class ZeroCommentsAnalyzerFacts
{
    [Fact]
    public Task Reports_comments_and_doc_comments_but_allows_preprocessor_directives()
    {
        var test = Verify<ZeroCommentsAnalyzer>.Create("""
            #nullable enable
            /// <summary>Doc</summary>
            public sealed class Sample
            {
                {|DB0060:// line|}
                public int Value { get; }
                {|DB0060:/* block */|}
                public int Other => 1;
            }
            """);
        test.ExpectedDiagnostics.Add(new DiagnosticResult(Rules.ZeroComments).WithSpan(2, 4, 3, 1).WithArguments("Test0.cs"));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task Exempts_generated_files_and_behavior_scripts()
    {
        var test = Verify<ZeroCommentsAnalyzer>.Create("");
        test.TestState.Sources.Add(("Generated.g.cs", "// generated\npublic sealed class A { }"));
        test.TestState.Sources.Add(("Spec.feature.cs", "// feature\npublic sealed class B { }"));
        test.TestState.Sources.Add(("obj/Debug/Temp.cs", "// obj\npublic sealed class C { }"));
        test.TestState.Sources.Add(("Features/CreativeStudio/Scripts/director.cs", "// script\npublic sealed class D { }"));
        test.TestState.Sources.Add(("Features/Experiences/Ino/ino-router.cs", "// exp\npublic sealed class E { }"));
        test.TestState.Sources.Add(("ScreenAnalyzerFacts.cs", "// payload\npublic sealed class F { }"));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }
}

public sealed class FileLengthAnalyzerFacts
{
    [Fact]
    public Task File_within_250_lines_reports_nothing()
    {
        var lines = string.Join("\n", Enumerable.Range(1, 247).Select(i => $"    public int P{i} => {i};"));
        return Verify<FileLengthAnalyzer>.Diagnostics("public sealed class Small\n{\n" + lines + "\n}");
    }

    [Fact]
    public Task File_over_250_lines_reports_DB0061()
    {
        var lines = string.Join("\n", Enumerable.Range(1, 250).Select(i => $"    public int P{i} => {i};"));
        var test = Verify<FileLengthAnalyzer>.Create("public sealed class Big\n{\n" + lines + "\n}");
        test.TestBehaviors |= TestBehaviors.SkipSuppressionCheck;
        test.ExpectedDiagnostics.Add(new DiagnosticResult(Rules.FileLength).WithSpan(1, 1, 1, 1).WithArguments("Test0.cs", 253));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task Generated_file_over_250_lines_is_exempt()
    {
        var lines = string.Join("\n", Enumerable.Range(1, 260).Select(i => $"    public int P{i} => {i};"));
        var test = Verify<FileLengthAnalyzer>.Create("");
        test.TestState.Sources.Add(("Big.g.cs", "public sealed class Big\n{\n" + lines + "\n}"));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }
}

public sealed class MethodLengthAnalyzerFacts
{
    [Fact]
    public Task Method_and_local_function_over_30_lines_report_DB0062()
    {
        var body = string.Join("\n", Enumerable.Range(1, 29).Select(i => $"        x += {i};"));
        var source = "public sealed class Ops\n{\n    public int {|DB0062:TooLong|}()\n    {\n        var x = 0;\n" + body + "\n        return x;\n    }\n    public int {|DB0062:Outer|}()\n    {\n        int {|DB0062:LocalLong|}()\n        {\n            var x = 0;\n" + body + "\n            return x;\n        }\n        return LocalLong();\n    }\n}";
        var test = Verify<MethodLengthAnalyzer>.Create(source);
        test.TestBehaviors |= TestBehaviors.SkipSuppressionCheck;
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task Method_of_30_lines_reports_nothing()
    {
        var body = string.Join("\n", Enumerable.Range(1, 25).Select(i => $"        x += {i};"));
        var source = "public sealed class Ops\n{\n    public int Ok()\n    {\n        var x = 0;\n" + body + "\n        return x;\n    }\n}";
        return Verify<MethodLengthAnalyzer>.Diagnostics(source);
    }
}

public sealed class SealedTestClassAnalyzerFacts
{
    private const string XunitStubs = """
        namespace Xunit
        {
            [System.AttributeUsage(System.AttributeTargets.Method)] public class FactAttribute : System.Attribute { }
            [System.AttributeUsage(System.AttributeTargets.Method)] public sealed class TheoryAttribute : FactAttribute { }
        }
        """;

    [Fact]
    public Task Unsealed_concrete_test_class_reports_DB0063()
    {
        var test = Verify<SealedTestClassAnalyzer>.Create("""
            using Xunit;
            public class {|DB0063:UnsealedFacts|}
            {
                [Fact] public void Checks() { }
            }
            public class {|DB0063:UnsealedTheoryFacts|}
            {
                [Theory] public void Checks() { }
            }
            public sealed class SealedFacts
            {
                [Fact] public void Checks() { }
            }
            public abstract class BaseFacts
            {
                [Fact] public void Checks() { }
            }
            """);
        test.TestState.Sources.Add(("XunitStubs.cs", XunitStubs));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }
}

public sealed class SuppressionAndEmptyCatchAnalyzerFacts
{
    [Fact]
    public Task Pragma_warning_disable_and_empty_catch_report_DB0064()
    {
        var test = Verify<SuppressionAndEmptyCatchAnalyzer>.Create("""
            using System;
            public sealed class Sample
            {
                {|DB0064:#pragma warning disable CS0168|}
                public void Run()
                {
                    try { Console.WriteLine(); } {|DB0064:catch|} { }
                    try { Console.WriteLine(); } {|DB0064:catch|} (InvalidOperationException) { }
                    try { Console.WriteLine(); } catch (Exception) { throw; }
                }
                #pragma warning restore CS0168
            }
            """);
        test.TestBehaviors |= TestBehaviors.SkipSuppressionCheck;
        return test.RunAsync(TestContext.Current.CancellationToken);
    }
}
