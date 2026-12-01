using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Architecture.Tests.Unit;

// One default-neuron-key rule: DefaultNeuronKeyAttribute.Of reads [DefaultNeuronKey] only. A contract that also keeps a DefaultKey
// member for C# call sites declares it as [DefaultNeuronKey(DefaultKey)], so the two can never name different keys.
public sealed class DefaultNeuronKeyFacts
{
    [Fact]
    public void AContractWithADefaultKeyMemberDeclaresItAsItsDefaultNeuronKey()
    {
        var files = Repository.SourceFiles(Repository.SourceRoot, "*.cs")
            .Concat(Repository.SourceFiles(Repository.FrameworkRoot, "*.cs"))
            .Where(path => SyntaxCache.ReadText(path).Contains("DefaultKey", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        var offenders = new List<string>();
        foreach (var src in SyntaxCache.GetAll(files))
        {
            foreach (var contract in src.Root.DescendantNodes().OfType<InterfaceDeclarationSyntax>().Where(DeclaresDefaultKey))
            {
                if (!contract.AttributeLists.SelectMany(list => list.Attributes).Any(NamesItsDefaultKey))
                {
                    offenders.Add($"{Repository.Relative(src.FullPath)}: {contract.Identifier.Text}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "These contracts declare DefaultKey without [DefaultNeuronKey(DefaultKey)]; slots, the CLI and tool schemas would not see it:\n"
            + string.Join("\n", offenders));
    }

    private static bool DeclaresDefaultKey(InterfaceDeclarationSyntax contract) => contract.Members.Any(member => member switch
    {
        FieldDeclarationSyntax field => field.Declaration.Variables.Any(variable => variable.Identifier.Text == "DefaultKey"),
        PropertyDeclarationSyntax property => property.Identifier.Text == "DefaultKey",
        _ => false,
    });

    private static bool NamesItsDefaultKey(AttributeSyntax attribute)
        => attribute.Name.ToString().Split('.')[^1] is "DefaultNeuronKey" or "DefaultNeuronKeyAttribute"
           && attribute.ArgumentList?.Arguments is [{ Expression: IdentifierNameSyntax { Identifier.Text: "DefaultKey" } }];
}
