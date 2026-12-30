using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.Architecture.Tests.Unit;

/// <summary>
/// Monotonic architecture ratchet preventing new raw view-JSON substring assertions
/// (Assert.Contains / Assert.DoesNotContain against View.GetRawText(), ViewValidation.Serialize(...),
/// or SerializeView(...)). Use IntoChat.Testing.ViewQuery instead.
/// </summary>
public sealed class RawViewJsonAssertionRatchetFacts
{
    // Exact post-migration violation count across unmigrated test files. Burn down to 0 in follow-up PRs.
    private const int RawViewJsonSubstringAssertionCeiling = 137;

    private static readonly string[] MigratedScreenTestFiles =
    [
        "software/intochat/settings/Specs/OnboardingScreenFacts.cs",
        "tests/IntoChat.Tests.Unit/ComputeQuotaPropagationFacts.cs",
        "software/intochat/files/Specs/FilesPickerAndOpenIntentFacts.cs",
        "software/intochat/settings/Specs/TeamInviteFacts.cs",
        "software/intochat/ui/Specs/UsageCloudBillingFacts.cs",
        "software/intochat/chat/Specs/FailedMessageRetryFacts.cs",
        "tests/IntoChat.Tests.Unit/CalendarAndMemoryImportFacts.cs",
    ];

    [Fact]
    public void RawViewJsonSubstringAssertionsDoNotExceedRatchetCeiling()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var violations = FindViolations(root);
        Assert.True(
            violations.Count <= RawViewJsonSubstringAssertionCeiling,
            $"Raw view-JSON substring assertions ({violations.Count}) exceeded ceiling ({RawViewJsonSubstringAssertionCeiling}). Use IntoChat.Testing.ViewQuery instead:\n{string.Join('\n', violations)}");
    }

    [Fact]
    public void MigratedScreenTestFilesHaveZeroRawViewJsonSubstringAssertions()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var violations = new List<string>();
        foreach (var relativePath in MigratedScreenTestFiles)
        {
            var fullPath = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"Expected migrated test file to exist: {relativePath}");
            violations.AddRange(FindViolationsInSource(File.ReadAllText(fullPath), relativePath));
        }

        Assert.True(
            violations.Count == 0,
            $"Migrated screen test files must have zero raw view-JSON substring assertions, but found {violations.Count}:\n{string.Join('\n', violations)}");
    }

    [Fact]
    public void ScannerDetectsNewRawViewJsonSubstringAssertionsAndIgnoresNonViewStrings()
    {
        const string sample = """
            using IntoChat.Sdk.UI;
            using Xunit;
            public sealed class SampleFacts
            {
                public void Test(dynamic pub, dynamic screen, string message)
                {
                    var json = pub.View.GetRawText();
                    Assert.Contains("foo", json, StringComparison.Ordinal);
                    Assert.DoesNotContain("bar", ViewValidation.Serialize(screen.Render()), StringComparison.Ordinal);
                    Assert.Contains("baz", SerializeView(screen.Render()), StringComparison.Ordinal);
                    Assert.Contains("ok", message, StringComparison.Ordinal);
                }
                private static string SerializeView(object view) => view.ToString()!;
            }
            """;

        var hits = FindViolationsInSource(sample, "SampleFacts.cs");
        Assert.Equal(3, hits.Count);
    }

    private static List<string> FindViolations(string root)
    {
        var violations = new List<string>();
        foreach (var file in EnumerateTestCsFiles(root))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.EndsWith("/RawViewJsonAssertionRatchetFacts.cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            if (!text.Contains("Assert.Contains", StringComparison.Ordinal)
                && !text.Contains("Assert.DoesNotContain", StringComparison.Ordinal))
            {
                continue;
            }

            violations.AddRange(FindViolationsInSource(text, relative));
        }

        return violations;
    }

    private static IEnumerable<string> EnumerateTestCsFiles(string root)
    {
        var testsDir = Path.Combine(root, "tests");
        if (Directory.Exists(testsDir))
        {
            foreach (var file in Directory.EnumerateFiles(testsDir, "*.cs", SearchOption.AllDirectories))
            {
                if (!IsIgnoredTestFile(file))
                {
                    yield return file;
                }
            }
        }

        var softwareDir = Path.Combine(root, "software");
        if (Directory.Exists(softwareDir))
        {
            foreach (var file in Directory.EnumerateFiles(softwareDir, "*.cs", SearchOption.AllDirectories))
            {
                if (IsIgnoredTestFile(file))
                {
                    continue;
                }

                var normalized = file.Replace('\\', '/');
                if (normalized.Contains("/Specs/", StringComparison.OrdinalIgnoreCase)
                    || normalized.Contains(".Tests.", StringComparison.OrdinalIgnoreCase)
                    || normalized.Contains(".Tests/", StringComparison.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }
        }
    }

    private static bool IsIgnoredTestFile(string path)
        => ArchitectureSourceScanner.IsIgnoredPath(path)
            || path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".feature.cs", StringComparison.OrdinalIgnoreCase);

    internal static List<string> FindViolationsInSource(string source, string displayPath)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var root = tree.GetCompilationUnitRoot();

        var rawViewHelperMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "SerializeView",
        };

        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (ContainsDirectRawViewExpression(method))
            {
                rawViewHelperMethods.Add(method.Identifier.Text);
            }
        }

        var rawViewVariables = new HashSet<string>(StringComparer.Ordinal);
        bool added;
        do
        {
            added = false;
            foreach (var declarator in root.DescendantNodes().OfType<VariableDeclaratorSyntax>())
            {
                if (declarator.Initializer is { Value: { } value }
                    && IsRawViewExpression(value, rawViewHelperMethods, rawViewVariables))
                {
                    added |= rawViewVariables.Add(declarator.Identifier.Text);
                }
            }

            foreach (var assignment in root.DescendantNodes().OfType<AssignmentExpressionSyntax>())
            {
                if (IsRawViewExpression(assignment.Right, rawViewHelperMethods, rawViewVariables)
                    && TryGetAssignedIdentifier(assignment.Left, out var name))
                {
                    added |= rawViewVariables.Add(name);
                }
            }
        }
        while (added);

        var violations = new List<string>();
        foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (invocation.Expression is not MemberAccessExpressionSyntax memberAccess)
            {
                continue;
            }

            var methodName = memberAccess.Name.Identifier.Text;
            if (methodName is not ("Contains" or "DoesNotContain"))
            {
                continue;
            }

            if (memberAccess.Expression is not IdentifierNameSyntax { Identifier.Text: "Assert" })
            {
                continue;
            }

            var args = invocation.ArgumentList.Arguments;
            if (args.Count < 2)
            {
                continue;
            }

            var haystackArg = args[1].Expression;
            if (IsRawViewExpression(haystackArg, rawViewHelperMethods, rawViewVariables))
            {
                var line = invocation.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                violations.Add($"{displayPath}:{line}: Assert.{methodName} against raw view JSON");
            }
        }

        return violations;
    }

    private static bool ContainsDirectRawViewExpression(SyntaxNode node)
        => node.DescendantNodesAndSelf().Any(static n => IsDirectRawViewNode(n));

    private static bool IsDirectRawViewNode(SyntaxNode node)
    {
        if (node is InvocationExpressionSyntax invocation && invocation.Expression is MemberAccessExpressionSyntax ma)
        {
            var name = ma.Name.Identifier.Text;
            if (string.Equals(name, "GetRawText", StringComparison.Ordinal)
                && EndsWithMemberName(ma.Expression, "View"))
            {
                return true;
            }

            if (string.Equals(name, "Serialize", StringComparison.Ordinal)
                && EndsWithMemberName(ma.Expression, "ViewValidation"))
            {
                return true;
            }

            if (string.Equals(name, "OptionsFor", StringComparison.Ordinal)
                && invocation.ArgumentList.Arguments.Any(static a => a.Expression.ToString().Contains("typeof(View)", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsRawViewExpression(
        ExpressionSyntax expression,
        HashSet<string> helperMethods,
        HashSet<string> rawViewVariables)
    {
        if (ContainsDirectRawViewExpression(expression))
        {
            return true;
        }

        foreach (var invocation in expression.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
        {
            var invokedName = invocation.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.Text,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.Text,
                _ => null,
            };

            if (invokedName is not null && helperMethods.Contains(invokedName))
            {
                return true;
            }
        }

        if (rawViewVariables.Count == 0)
        {
            return false;
        }

        foreach (var id in expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            if (id.Parent is MemberAccessExpressionSyntax parentMa && parentMa.Name == id)
            {
                continue;
            }

            if (rawViewVariables.Contains(id.Identifier.Text))
            {
                return true;
            }
        }

        return false;
    }

    private static bool EndsWithMemberName(ExpressionSyntax expr, string memberName)
    {
        while (expr is PostfixUnaryExpressionSyntax postfix)
        {
            expr = postfix.Operand;
        }

        return expr switch
        {
            IdentifierNameSyntax id => string.Equals(id.Identifier.Text, memberName, StringComparison.Ordinal),
            MemberAccessExpressionSyntax ma => string.Equals(ma.Name.Identifier.Text, memberName, StringComparison.Ordinal),
            MemberBindingExpressionSyntax mb => string.Equals(mb.Name.Identifier.Text, memberName, StringComparison.Ordinal),
            _ => false,
        };
    }

    private static bool TryGetAssignedIdentifier(ExpressionSyntax target, out string name)
    {
        switch (target)
        {
            case IdentifierNameSyntax id:
                name = id.Identifier.Text;
                return true;
            case MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } ma:
                name = ma.Name.Identifier.Text;
                return true;
            default:
                name = string.Empty;
                return false;
        }
    }
}
