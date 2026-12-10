using System.Text.RegularExpressions;

namespace IntoChat.OS.Architecture.Tests.Unit;

// A user-controlled path is confined through DigitalBrain's PathConfinement (ResolveUnder, IsInside, RequireNoLinksBelow),
// which compares the way the OS compares paths and refuses links below a trusted root. Hand-rolled
// `full.StartsWith(root + separator)` checks drifted: case-insensitive on Linux, `root` matching `rootX`, no link check.
public sealed partial class PathConfinementFacts
{
    // A StartsWith whose argument names a separator, or a variable named like a root.
    [GeneratedRegex(@"\.StartsWith\(\s*[^;\n]*Path\.(?:Alt)?DirectorySeparatorChar|\.StartsWith\(\s*\w*[Rr]oot\w*\s*[,)]", RegexOptions.CultureInvariant)]
    private static partial Regex DirectPrefixCheck();

    // A local built by appending a separator (`prefix = ...`, `prefix += ...`), then used as a StartsWith
    // prefix. The name is not a root name, so every local built this way is followed whichever it is called.
    [GeneratedRegex(@"\b(?<name>\w+)\s*(?:\+)?=\s*[^;]*Path\.(?:Alt)?DirectorySeparatorChar[^;]*;", RegexOptions.CultureInvariant)]
    private static partial Regex SeparatorPrefix();

    [Fact]
    public void ModulesAndHostConfineUserPathsThroughPathConfinement()
    {
        var host = Path.Combine(Repository.Root, ModuleFolderFacts.SourceFolder, "IntoChat.OS.Host");
        var offenders = Repository.ModuleRootSourceFiles("*.cs")
            .Concat(Repository.SourceFiles(host, "*.cs"))
            .Where(path => HandRollsConfinement(File.ReadAllText(path)))
            .Select(Repository.Relative)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(offenders.Length == 0,
            "Confine paths through PathConfinement.ResolveUnder / IsInside / RequireNoLinksBelow (DigitalBrain.Capabilities.Storage.Confinement), "
            + "not a hand-rolled StartsWith(root...) check:\n" + string.Join('\n', offenders));
    }

    [Theory]
    [InlineData("if (!full.StartsWith(root + Path.DirectorySeparatorChar, cmp)) { }")]
    [InlineData("if (!fullPath.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) { }")]
    [InlineData("var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;\nreturn full.StartsWith(prefix, c);")]
    [InlineData("while (dir.StartsWith(fullRoot, comparison)) { }")]
    [InlineData("fullDest += Path.DirectorySeparatorChar;\nif (!full.StartsWith(fullDest, cmp)) { }")]
    [InlineData("var guard = other;\nguard += Path.AltDirectorySeparatorChar;\nif (!candidate.StartsWith(guard)) { }")]
    public void TheDetectorCatchesTheHandRolledShapes(string source)
        => Assert.True(HandRollsConfinement(source));

    [Theory]
    [InlineData("if (key.StartsWith(prefix, StringComparison.Ordinal)) { }")]
    [InlineData("var rel = Path.GetRelativePath(root, full).Replace(Path.DirectorySeparatorChar, '/');")]
    [InlineData("return PathConfinement.IsInside(full, root);")]
    public void TheDetectorLeavesOtherPrefixesAlone(string source)
        => Assert.False(HandRollsConfinement(source));

    private static bool HandRollsConfinement(string source)
    {
        if (DirectPrefixCheck().IsMatch(source)) { return true; }
        foreach (Match built in SeparatorPrefix().Matches(source))
        {
            var name = Regex.Escape(built.Groups["name"].Value);
            if (Regex.IsMatch(source, @"\.StartsWith\(\s*" + name + @"\s*[,)]", RegexOptions.CultureInvariant)) { return true; }
        }

        return false;
    }
}
