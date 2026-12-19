using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.Session;

internal static partial class WorkspaceSourceWalker
{
    internal sealed record ScannedFile(
        string RelativePath,
        int LineCount,
        bool IsTest,
        string Tier0Id,
        string Tier0Label,
        string Tier0Kind,
        string Tier0Path,
        string Tier1Id,
        string Tier1Label,
        string Tier1Kind,
        string Tier1Path);

    private static readonly HashSet<string> IgnoredDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".idea", ".dart_tool", ".worktrees", "bin", "obj", "build", "node_modules", "TestResults", "artifacts", "packages",
    };

    private static readonly HashSet<string> SourceExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".dart", ".proto", ".csproj", ".yaml", ".yml", ".json", ".md", ".razor",
    };

    public static List<ScannedFile> ScanRepository(string repoRoot, ILogger? log, CancellationToken ct)
    {
        var results = new List<ScannedFile>(2048);
        ScanDirectory(repoRoot, repoRoot, 0, results, log, ct);
        return results;
    }

    private static void ScanDirectory(
        string repoRoot, string currentDir, int depth, List<ScannedFile> results, ILogger? log, CancellationToken ct)
    {
        if (depth > 9 || results.Count >= 6000) { return; }
        ct.ThrowIfCancellationRequested();
        ScanFilesInDir(repoRoot, currentDir, results, log);
        foreach (var sub in SafeEnumerate(currentDir, directories: true, log))
        {
            var name = Path.GetFileName(sub);
            if (!name.StartsWith('.') && !IgnoredDirs.Contains(name))
            {
                ScanDirectory(repoRoot, sub, depth + 1, results, log, ct);
            }
        }
    }

    private static void ScanFilesInDir(string repoRoot, string currentDir, List<ScannedFile> results, ILogger? log)
    {
        foreach (var file in SafeEnumerate(currentDir, directories: false, log))
        {
            if (results.Count >= 6000) { break; }
            if (!SourceExtensions.Contains(Path.GetExtension(file))) { continue; }
            try
            {
                var info = new FileInfo(file);
                if (info.Length == 0 || info.Length > 2 * 1024 * 1024) { continue; }
                results.Add(ClassifyFile(Path.GetRelativePath(repoRoot, file).Replace('\\', '/'), CountLinesFast(file)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (log is not null) { LogAtlasScanSkipped(log, ex, file); }
            }
        }
    }

    private static IEnumerable<string> SafeEnumerate(string dir, bool directories, ILogger? log)
    {
        try { return directories ? Directory.EnumerateDirectories(dir) : Directory.EnumerateFiles(dir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (log is not null) { LogAtlasScanSkipped(log, ex, dir); }
            return [];
        }
    }

    private static ScannedFile ClassifyFile(string rel, int lines)
    {
        var p = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var isTest = p[0].Equals("tests", StringComparison.OrdinalIgnoreCase)
            || (p.Length > 1 && p[0].Equals("ui", StringComparison.OrdinalIgnoreCase) && p[1].Equals("test", StringComparison.OrdinalIgnoreCase))
            || (p.Length > 1 && p[0].Equals("framework", StringComparison.OrdinalIgnoreCase) && p[1].Equals("tests", StringComparison.OrdinalIgnoreCase))
            || rel.EndsWith("Facts.cs", StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith("_test.dart", StringComparison.OrdinalIgnoreCase);

        if (TryClassifySrc(rel, p, lines, isTest, out var srcResult)) { return srcResult; }
        if (p[0].Equals("ui", StringComparison.OrdinalIgnoreCase)) { return ClassifyUi(rel, p, lines, isTest); }
        if (p[0].Equals("framework", StringComparison.OrdinalIgnoreCase)) { return ClassifyFramework(rel, p, lines, isTest); }
        if (isTest)
        {
            var suite = p.Length >= 2 ? p[1] : "Unit";
            return new(rel, lines, true, "layer:tests", "Tests Suite", "tests", "tests",
                $"test:{suite}", suite.Replace("IntoChat.OS.", string.Empty, StringComparison.Ordinal), "test-suite", $"tests/{suite}");
        }
        return new(rel, lines, isTest, "layer:kernel", "Kernel, AppHost & Contracts", "kernel", ".", "src:root", "CLI & Root", "project", ".");
    }

    private static bool TryClassifySrc(string rel, string[] p, int lines, bool isTest, out ScannedFile file)
    {
        if (!p[0].Equals("src", StringComparison.OrdinalIgnoreCase)) { file = null!; return false; }
        if (p.Length >= 4 && p[1].Equals("IntoChat.OS.Core", StringComparison.OrdinalIgnoreCase) && p[2].Equals("Contexts", StringComparison.OrdinalIgnoreCase))
        {
            var ctx = p[3];
            var slice = p.Length >= 5 && !p[4].EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? p[4] : "Root";
            file = new(rel, lines, isTest, $"ctx:{ctx}", $"{ctx} Context", "context", $"src/IntoChat.OS.Core/Contexts/{ctx}",
                $"slice:{ctx}/{slice}", $"{ctx} · {slice}", "slice", slice == "Root" ? $"src/IntoChat.OS.Core/Contexts/{ctx}" : $"src/IntoChat.OS.Core/Contexts/{ctx}/{slice}");
            return true;
        }
        if (p.Length >= 4 && p[1].Equals("IntoChat.OS.Core", StringComparison.OrdinalIgnoreCase) && p[2].Equals("Features", StringComparison.OrdinalIgnoreCase))
        {
            var feat = p[3];
            file = new(rel, lines, isTest, "layer:features", "Features & Skills", "layer", "src/IntoChat.OS.Core/Features",
                $"feat:{feat}", feat, "feature", $"src/IntoChat.OS.Core/Features/{feat}");
            return true;
        }
        if (p.Length >= 2 && p[1].Contains("Sandbox", StringComparison.OrdinalIgnoreCase))
        {
            var sub = p.Length >= 3 && !p[2].EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? p[2] : "Host";
            file = new(rel, lines, isTest, "layer:sandbox", "Roslyn & BDD Sandbox", "sandbox", "src/IntoChat.OS.Sandbox",
                $"sandbox:{sub}", $"Sandbox · {sub}", "module", sub == "Host" ? "src/IntoChat.OS.Sandbox" : $"src/IntoChat.OS.Sandbox/{sub}");
            return true;
        }
        var proj = p.Length >= 2 ? p[1] : "src";
        var area = p.Length >= 3 && !p[2].Contains('.', StringComparison.Ordinal) ? $"{proj}/{p[2]}" : proj;
        file = new(rel, lines, isTest, "layer:kernel", "Kernel, AppHost & Contracts", "kernel", "src", $"src:{area}", area, "project", $"src/{area}");
        return true;
    }

    private static ScannedFile ClassifyUi(string rel, string[] p, int lines, bool isTest)
    {
        if (isTest) { return new(rel, lines, true, "layer:tests", "Tests Suite", "tests", "tests", "test:ui", "Flutter Widget Tests", "test-suite", "ui/test"); }
        var area = p.Length >= 3 && p[1].Equals("lib", StringComparison.OrdinalIgnoreCase) ? p[2] : "shell";
        if (area.Equals("src", StringComparison.OrdinalIgnoreCase) && p.Length >= 4) { area = $"src/{p[3]}"; }
        return new(rel, lines, false, "layer:ui", "Flutter UI Shell", "frontend", "ui/lib", $"ui:{area}", $"UI · {area}", "ui-slice", $"ui/lib/{area}");
    }

    private static ScannedFile ClassifyFramework(string rel, string[] p, int lines, bool isTest)
    {
        if (isTest) { return new(rel, lines, true, "layer:tests", "Tests Suite", "tests", "tests", "test:framework", "Framework Tests", "test-suite", "framework/tests"); }
        var pkg = p.Length >= 3 ? p[2] : "DigitalBrain";
        return new(rel, lines, false, "layer:framework", "DigitalBrain Framework", "framework", "framework/src", $"fw:{pkg}", pkg, "package", $"framework/src/{pkg}");
    }

    private static int CountLinesFast(string path)
    {
        var count = 1;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 16_384);
        Span<byte> buf = stackalloc byte[8192];
        int read;
        while ((read = fs.Read(buf)) > 0)
        {
            for (var i = 0; i < read; i++) { if (buf[i] == (byte)'\n') { count++; } }
        }
        return count;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "CodebaseAtlasBuilder skipped unreadable path '{Path}'.")]
    private static partial void LogAtlasScanSkipped(ILogger logger, Exception exception, string path);
}
