using System.Security;
using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed class WorktreeRoslynAnalyzer : IWorktreeRoslyn
{
    private const int MaxAnalyzedFiles = 500;
    private const int MaxDiagnostics = 100;
    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
    private static readonly Lazy<MetadataReference[]> RuntimeReferences = new(LoadRuntimeReferences);

    public async Task<IReadOnlyList<WorktreeSymbolInfo>> InspectSymbolsAsync(
        string worktreeRoot,
        string? relativeFilter = null,
        CancellationToken ct = default)
    {
        var normalizedRoot = NormalizeRoot(worktreeRoot);
        var files = EnumerateConfinedCSharpFiles(normalizedRoot, relativeFilter);
        var symbols = new List<WorktreeSymbolInfo>();

        foreach (var (relPath, fullPath) in files)
        {
            ct.ThrowIfCancellationRequested();
            var text = await File.ReadAllTextAsync(fullPath, Encoding.UTF8, ct).ConfigureAwait(false);
            var tree = CSharpSyntaxTree.ParseText(text, ParseOptions, path: relPath, cancellationToken: ct);
            var root = await tree.GetRootAsync(ct).ConfigureAwait(false);

            foreach (var decl in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                var ns = decl.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name.ToString() ?? string.Empty;
                var kind = decl switch
                {
                    ClassDeclarationSyntax => "class",
                    RecordDeclarationSyntax r when r.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) => "record struct",
                    RecordDeclarationSyntax => "record",
                    InterfaceDeclarationSyntax => "interface",
                    StructDeclarationSyntax => "struct",
                    EnumDeclarationSyntax => "enum",
                    _ => "type",
                };
                var line = decl.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                var members = ExtractMemberNames(decl);
                symbols.Add(new WorktreeSymbolInfo(decl.Identifier.Text, ns, kind, relPath, line, members));
            }
        }

        return [.. symbols.OrderBy(static s => s.FilePath, StringComparer.Ordinal).ThenBy(static s => s.Line)];
    }

    public async Task<IReadOnlyList<WorktreeDiagnostic>> AnalyzeAsync(
        string worktreeRoot,
        IReadOnlyList<string>? relativePaths = null,
        CancellationToken ct = default)
    {
        var normalizedRoot = NormalizeRoot(worktreeRoot);
        List<(string RelPath, string FullPath)> targetFiles;

        if (relativePaths is { Count: > 0 })
        {
            targetFiles = [];
            foreach (var raw in relativePaths)
            {
                var resolved = ResolveConfinedCSharpPath(normalizedRoot, raw);
                if (File.Exists(resolved.FullPath))
                {
                    targetFiles.Add(resolved);
                }
            }
        }
        else
        {
            targetFiles = EnumerateConfinedCSharpFiles(normalizedRoot, filter: null);
        }

        if (targetFiles.Count == 0)
        {
            return [];
        }

        // Include sibling C# files in the same directories/worktree (up to MaxAnalyzedFiles) so cross-file references resolve cleanly.
        var allFiles = EnumerateConfinedCSharpFiles(normalizedRoot, filter: null);
        var targetRelSet = targetFiles.Select(static f => f.RelPath).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var trees = new List<(string RelPath, SyntaxTree Tree)>(allFiles.Count);
        foreach (var (rel, full) in allFiles)
        {
            ct.ThrowIfCancellationRequested();
            var text = await File.ReadAllTextAsync(full, Encoding.UTF8, ct).ConfigureAwait(false);
            var tree = CSharpSyntaxTree.ParseText(text, ParseOptions, path: rel, cancellationToken: ct);
            trees.Add((rel, tree));
        }

        var hasExternalProjectRefs = Directory.EnumerateFiles(normalizedRoot, "*.csproj", SearchOption.AllDirectories)
            .Any(p =>
            {
                var content = File.ReadAllText(p);
                return content.Contains("PackageReference", StringComparison.Ordinal)
                    || content.Contains("ProjectReference", StringComparison.Ordinal);
            });

        var diagnostics = new List<WorktreeDiagnostic>();
        if (!hasExternalProjectRefs)
        {
            using var adhoc = new AdhocWorkspace();
            var projectId = ProjectId.CreateNewId(debugName: "WorktreeAnalysis");
            var projectInfo = ProjectInfo.Create(
                    projectId,
                    VersionStamp.Create(),
                    "WorktreeAnalysis",
                    "WorktreeAnalysis",
                    LanguageNames.CSharp)
                .WithParseOptions(ParseOptions)
                .WithCompilationOptions(new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable))
                .WithMetadataReferences(RuntimeReferences.Value);

            var project = adhoc.AddProject(projectInfo);
            var docIdsByRel = new Dictionary<string, DocumentId>(StringComparer.OrdinalIgnoreCase);
            foreach (var (rel, tree) in trees)
            {
                var sourceText = await tree.GetTextAsync(ct).ConfigureAwait(false);
                var doc = project.AddDocument(rel, sourceText, filePath: rel);
                project = doc.Project;
                docIdsByRel[rel] = doc.Id;
            }

            foreach (var (rel, _) in trees)
            {
                if (!targetRelSet.Contains(rel) || !docIdsByRel.TryGetValue(rel, out var docId))
                {
                    continue;
                }

                var doc = project.GetDocument(docId);
                var model = doc is not null
                    ? await doc.GetSemanticModelAsync(ct).ConfigureAwait(false)
                    : null;
                if (model is null)
                {
                    continue;
                }

                foreach (var diag in model.GetDiagnostics(cancellationToken: ct))
                {
                    if (diag.Severity < DiagnosticSeverity.Warning)
                    {
                        continue;
                    }

                    var line = diag.Location.GetLineSpan().StartLinePosition.Line + 1;
                    diagnostics.Add(new WorktreeDiagnostic(
                        diag.Id,
                        diag.Severity.ToString(),
                        diag.GetMessage(System.Globalization.CultureInfo.InvariantCulture),
                        rel,
                        line));
                    if (diagnostics.Count >= MaxDiagnostics)
                    {
                        return diagnostics;
                    }
                }
            }

            return diagnostics;
        }

        // When external NuGet / multi-project references exist on disk, run full semantic compilation using
        // project.assets.json + shared framework references so semantic errors are never missed.
        var semanticService = new DevBoxRoslynService();
        var semanticDiagnostics = await semanticService.DiagnosticsAsync(
            normalizedRoot,
            relativePath: null,
            projectName: null,
            limit: MaxDiagnostics,
            ct).ConfigureAwait(false);

        foreach (var entry in semanticDiagnostics)
        {
            if (targetRelSet.Count > 0 && !targetRelSet.Contains(entry.RelativePath))
            {
                continue;
            }

            diagnostics.Add(new WorktreeDiagnostic(
                entry.Id,
                entry.Severity,
                entry.Message,
                entry.RelativePath,
                entry.Line));
            if (diagnostics.Count >= MaxDiagnostics)
            {
                return diagnostics;
            }
        }

        return diagnostics;
    }

    public async Task<WorktreeEditSummary> ApplyEditsAsync(
        string worktreeRoot,
        IReadOnlyList<WorktreeCSharpEdit> edits,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(edits);
        var normalizedRoot = NormalizeRoot(worktreeRoot);
        if (edits.Count == 0)
        {
            return new WorktreeEditSummary(true, [], [], string.Empty, "No edits requested.");
        }

        var stagedContent = new Dictionary<string, (string FullPath, string Original, string Updated)>(StringComparer.Ordinal);

        for (var i = 0; i < edits.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var edit = edits[i];
            var (relPath, fullPath) = ResolveConfinedCSharpPath(normalizedRoot, edit.RelativePath);

            string beforeEdit;
            string originalOnDisk;
            if (stagedContent.TryGetValue(relPath, out var existingStaged))
            {
                originalOnDisk = existingStaged.Original;
                beforeEdit = existingStaged.Updated;
            }
            else
            {
                originalOnDisk = File.Exists(fullPath)
                    ? await File.ReadAllTextAsync(fullPath, Encoding.UTF8, ct).ConfigureAwait(false)
                    : string.Empty;
                beforeEdit = originalOnDisk;
            }

            try
            {
                var updated = ApplySingleEdit(edit, relPath, beforeEdit, fileExists: File.Exists(fullPath) || stagedContent.ContainsKey(relPath));
                var syntaxCheck = CSharpSyntaxTree.ParseText(updated, ParseOptions, path: relPath, cancellationToken: ct);
                var syntaxErrors = syntaxCheck.GetDiagnostics(ct)
                    .Where(static d => d.Severity == DiagnosticSeverity.Error)
                    .Select(d => new WorktreeDiagnostic(
                        d.Id,
                        d.Severity.ToString(),
                        d.GetMessage(System.Globalization.CultureInfo.InvariantCulture),
                        relPath,
                        d.Location.GetLineSpan().StartLinePosition.Line + 1))
                    .ToArray();

                if (syntaxErrors.Length > 0)
                {
                    return new WorktreeEditSummary(
                        false,
                        [],
                        syntaxErrors,
                        string.Empty,
                        $"Edit {i + 1} ({edit.Kind} on '{relPath}') produced C# syntax error {syntaxErrors[0].Id} at line {syntaxErrors[0].Line}: {syntaxErrors[0].Message}");
                }

                stagedContent[relPath] = (fullPath, originalOnDisk, updated);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                return new WorktreeEditSummary(false, [], [], string.Empty, $"Edit {i + 1} ({edit.Kind} on '{relPath}') failed: {ex.Message}");
            }
        }

        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var touched = new List<string>(stagedContent.Count);
        var diffBuilder = new StringBuilder();

        foreach (var (relPath, entry) in stagedContent.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
        {
            if (string.Equals(entry.Original, entry.Updated, StringComparison.Ordinal))
            {
                continue;
            }

            var dir = Path.GetDirectoryName(entry.FullPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await File.WriteAllTextAsync(entry.FullPath, entry.Updated, utf8NoBom, ct).ConfigureAwait(false);
            touched.Add(relPath);
            diffBuilder.Append(LineDiff.Render(relPath, entry.Original, entry.Updated));
        }

        var postDiagnostics = touched.Count > 0
            ? await AnalyzeAsync(normalizedRoot, touched, ct).ConfigureAwait(false)
            : [];
        var hasErrors = postDiagnostics.Any(static d => d.Severity == nameof(DiagnosticSeverity.Error));

        return new WorktreeEditSummary(
            Succeeded: !hasErrors,
            TouchedFiles: [.. touched],
            Diagnostics: [.. postDiagnostics],
            Diff: diffBuilder.ToString(),
            Detail: hasErrors ? $"Post-edit semantic analysis reported {postDiagnostics.Count(static d => d.Severity == nameof(DiagnosticSeverity.Error))} error(s)." : null);
    }

    private static string ApplySingleEdit(WorktreeCSharpEdit edit, string relPath, string currentSource, bool fileExists)
        => edit.Kind switch
        {
            WorktreeCSharpEditKind.CreateTypeFile => CSharpAstEditor.CreateTypeFile(
                ParseOptions,
                edit.NamespaceName,
                edit.TypeKind,
                edit.TypeName,
                edit.BaseTypes,
                edit.Source,
                edit.MemberName),
            WorktreeCSharpEditKind.AddUsing => CSharpAstEditor.AddUsing(
                ParseOptions,
                relPath,
                currentSource,
                fileExists,
                edit.NamespaceName),
            WorktreeCSharpEditKind.AddOrReplaceMember => CSharpAstEditor.AddOrReplaceMember(
                ParseOptions,
                relPath,
                currentSource,
                fileExists,
                edit.TypeName,
                edit.MemberName,
                edit.Source),
            WorktreeCSharpEditKind.RemoveMember => CSharpAstEditor.RemoveMember(
                ParseOptions,
                relPath,
                currentSource,
                fileExists,
                edit.TypeName,
                edit.MemberName),
            _ => throw new InvalidOperationException($"Unsupported C# edit kind '{edit.Kind}'."),
        };

    private static string[] ExtractMemberNames(BaseTypeDeclarationSyntax decl) => decl switch
    {
        TypeDeclarationSyntax td =>
        [
            .. td.Members
                .Select(CSharpAstEditor.TryGetMemberIdentifier)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal),
        ],
        EnumDeclarationSyntax ed => [.. ed.Members.Select(static m => m.Identifier.Text)],
        _ => [],
    };

    private static string NormalizeRoot(string worktreeRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreeRoot);
        var full = PathConfinement.Normalize(worktreeRoot);
        if (!Directory.Exists(full))
        {
            throw new DirectoryNotFoundException($"Worktree directory does not exist: {full}");
        }

        return full;
    }

    private static (string RelPath, string FullPath) ResolveConfinedCSharpPath(string normalizedRoot, string rawRelativePath)
    {
        if (string.IsNullOrWhiteSpace(rawRelativePath))
        {
            throw new SecurityException("C# relative path must not be blank.");
        }

        var clean = rawRelativePath.Trim().Replace('\\', '/');
        if (clean.StartsWith('/') || Path.IsPathRooted(clean))
        {
            throw new SecurityException($"Path gate rejected rooted C# path '{rawRelativePath}'.");
        }

        var segments = clean.Split('/');
        if (segments.Any(static s => s.Length == 0 || s.StartsWith('.')))
        {
            throw new SecurityException($"Path gate rejected dot-segment or traversal path '{rawRelativePath}'.");
        }

        if (!clean.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            throw new SecurityException($"WorktreeRoslynAnalyzer only accepts '.cs' files; got '{rawRelativePath}'.");
        }

        try
        {
            return (clean, PathConfinement.ResolveUnder(normalizedRoot, clean, refuseLinks: true));
        }
        catch (ConfinementDenied denied)
        {
            throw new SecurityException($"Path gate rejected C# path escaping worktree root: '{rawRelativePath}'.", denied);
        }
    }

    private static List<(string RelPath, string FullPath)> EnumerateConfinedCSharpFiles(string normalizedRoot, string? filter)
    {
        var results = new List<(string RelPath, string FullPath)>();
        var pending = new Stack<string>([normalizedRoot]);

        while (pending.Count > 0 && results.Count < MaxAnalyzedFiles)
        {
            var dir = pending.Pop();
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (!name.StartsWith('.') && !CodeGraphService.SkippedDirectories.Contains(name))
                {
                    pending.Push(sub);
                }
            }

            foreach (var file in Directory.EnumerateFiles(dir, "*.cs"))
            {
                var rel = Path.GetRelativePath(normalizedRoot, file).Replace('\\', '/');
                if (!string.IsNullOrWhiteSpace(filter) && !rel.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                results.Add((rel, file));
                if (results.Count >= MaxAnalyzedFiles)
                {
                    break;
                }
            }
        }

        results.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.RelPath, b.RelPath));
        return results;
    }

    private static string RequireNonBlank(string? value, string paramName)
        => string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"{paramName} is required.", paramName)
            : value.Trim();

    private static MetadataReference[] LoadRuntimeReferences()
    {
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
        if (string.IsNullOrWhiteSpace(tpa))
        {
            return [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)];
        }

        var wantedPrefixes = new[]
        {
            "System.Private.CoreLib",
            "System.Runtime",
            "System.Collections",
            "System.Linq",
            "System.Console",
            "System.Text.",
            "System.IO",
            "System.Threading",
            "System.Net.",
            "netstandard",
        };

        var refs = new List<MetadataReference>();
        foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var fileName = Path.GetFileNameWithoutExtension(path);
            if (wantedPrefixes.Any(prefix => fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                && File.Exists(path))
            {
                refs.Add(MetadataReference.CreateFromFile(path));
            }
        }

        return refs.Count == 0
            ? [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]
            : [.. refs];
    }
}
