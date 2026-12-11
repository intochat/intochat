using System.Xml.Linq;
using IntoChat.OS.Tests.Support;

namespace IntoChat.OS.Modules.Flutter.Tests.Integration.Contracts;

internal static class UiContractFiles
{
    public static string Root { get; } = TestHome.RepoRoot();

    // Every project directory the solution lists (found through the solution, never by a path literal).
    public static IEnumerable<string> ProductionSourceDirectories()
        => XDocument.Load(Path.Combine(Root, TestHome.SolutionFile)).Descendants("Project")
            .Select(element => element.Attribute("Path")!.Value.Replace('\\', '/'))
            .Select(path => Path.GetFullPath(Path.Combine(Root, Path.GetDirectoryName(path)!)))
            .Where(Directory.Exists)
            .Distinct();

    // The Flutter package in the repository's ui/ folder.
    public static string DartFile(string package, string file)
    {
        var packageRoot = Path.Combine(TestHome.UiRoot, "lib", "src");
        var corePath = Path.GetFullPath(Path.Combine(packageRoot, package == "core" ? "core" : string.Empty, file));
        if (File.Exists(corePath)) { return corePath; }
        return Path.GetFullPath(Path.Combine(packageRoot, file));
    }

    public static string Dart(string package, string file)
        => File.ReadAllText(DartFile(package, file));
}
