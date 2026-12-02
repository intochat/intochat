using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Architecture.Tests.Unit;

public sealed class ZeroSlotAndZeroFlowFacts
{
    [Fact]
    public void ZeroSlotAttributesExistAcrossProductionSources()
    {
        var ct = TestContext.Current.CancellationToken;
        var roots = new[]
        {
            Path.Combine(Repository.FrameworkRoot, ModuleFolderFacts.SourceFolder),
            Path.Combine(Repository.Root, ModuleFolderFacts.SourceFolder),
        };

        var files = roots.SelectMany(r => Repository.SourceFiles(r, "*.cs")).Order(StringComparer.Ordinal).ToArray();
        var violations = new List<string>();
        foreach (var src in SyntaxCache.GetAll(files))
        {
            foreach (var attr in src.Root.DescendantNodes().OfType<AttributeSyntax>())
            {
                var name = RightmostIdentifier(attr.Name);
                if (name is "Slot" or "SlotAttribute")
                {
                    var line = src.Tree.GetLineSpan(attr.Span, ct).StartLinePosition.Line + 1;
                    violations.Add($"{Path.GetRelativePath(Repository.Root, src.FullPath)}:{line} [{attr.Name}]");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Production sources must declare zero [Slot] attributes:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void ZeroFlowSubclassesExistAcrossProductionSources()
    {
        var ct = TestContext.Current.CancellationToken;
        var roots = new[]
        {
            Path.Combine(Repository.FrameworkRoot, ModuleFolderFacts.SourceFolder),
            Path.Combine(Repository.Root, ModuleFolderFacts.SourceFolder),
        };

        var files = roots.SelectMany(r => Repository.SourceFiles(r, "*.cs")).Order(StringComparer.Ordinal).ToArray();
        var violations = new List<string>();
        foreach (var src in SyntaxCache.GetAll(files))
        {
            foreach (var typeDecl in src.Root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                if (typeDecl.BaseList is null)
                {
                    continue;
                }

                foreach (var baseType in typeDecl.BaseList.Types)
                {
                    if (IsFlowBaseType(baseType.Type))
                    {
                        var line = src.Tree.GetLineSpan(typeDecl.Span, ct).StartLinePosition.Line + 1;
                        violations.Add($"{Path.GetRelativePath(Repository.Root, src.FullPath)}:{line} {typeDecl.Identifier.Text} : {baseType.Type}");
                    }
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Production sources must contain zero Flow<T> subclasses:\n" + string.Join('\n', violations));
    }

    private static string RightmostIdentifier(NameSyntax name) => name switch
    {
        IdentifierNameSyntax id => id.Identifier.Text,
        GenericNameSyntax generic => generic.Identifier.Text,
        QualifiedNameSyntax qualified => RightmostIdentifier(qualified.Right),
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.Text,
        _ => name.ToString(),
    };

    private static bool IsFlowBaseType(TypeSyntax type) => type switch
    {
        GenericNameSyntax generic => generic.Identifier.Text == "Flow" && generic.TypeArgumentList.Arguments.Count >= 1,
        QualifiedNameSyntax qualified => IsFlowBaseType(qualified.Right),
        AliasQualifiedNameSyntax alias => IsFlowBaseType(alias.Name),
        _ => false,
    };
}
