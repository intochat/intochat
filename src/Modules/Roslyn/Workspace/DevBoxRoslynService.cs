using System.Globalization;
using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed class DevBoxRoslynService(ILogger<DevBoxRoslynService>? logger = null) : IDevBoxRoslynEngine
{
    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
    private readonly DevBoxRoslynWorkspaceLoader _loader = new(null);

    public async Task<RoslynSolutionStateSnapshot> GetStateAsync(string worktreeRoot, CancellationToken ct = default)
    {
        var normalizedRoot = DevBoxRoslynWorkspaceLoader.NormalizeRoot(worktreeRoot);
        using var loaded = await _loader.LoadAsync(normalizedRoot, ct).ConfigureAwait(false);
        var solution = loaded.Workspace.CurrentSolution;
        var projects = solution.Projects.ToArray();
        var docCount = loaded.DocumentRelativePaths.Count;

        var diags = await CollectDiagnosticsAsync(loaded, normalizedRoot, relativePath: null, projectName: null, limit: 200, ct).ConfigureAwait(false);
        var errors = diags.Count(static d => string.Equals(d.Severity, nameof(DiagnosticSeverity.Error), StringComparison.Ordinal));
        var warnings = diags.Count(static d => string.Equals(d.Severity, nameof(DiagnosticSeverity.Warning), StringComparison.Ordinal));

        return new RoslynSolutionStateSnapshot(
            SolutionOrProjectPath: loaded.EntryPath,
            Ready: true,
            ProjectCount: projects.Length,
            DocumentCount: docCount,
            LoadedReferencesCount: loaded.LoadedReferencesCount,
            ErrorCount: errors,
            WarningCount: warnings,
            Detail: null);
    }

    public async Task<RoslynSymbolMatch[]> SearchSymbolsAsync(string worktreeRoot, string query, int limit = 50, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var clamped = Math.Clamp(limit, 1, 200);
        using var loaded = await _loader.LoadAsync(worktreeRoot, ct).ConfigureAwait(false);
        var solution = loaded.Workspace.CurrentSolution;

        var declarations = await SymbolFinder.FindSourceDeclarationsAsync(
            solution,
            name => name.Contains(query, StringComparison.OrdinalIgnoreCase),
            SymbolFilter.TypeAndMember,
            ct).ConfigureAwait(false);

        var hits = new List<RoslynSymbolMatch>();
        foreach (var symbol in declarations)
        {
            var location = symbol.Locations.FirstOrDefault(static l => l.IsInSource);
            if (location?.SourceTree?.FilePath is not { } filePath || !loaded.DocumentRelativePaths.TryGetValue(filePath, out var relPath))
            {
                continue;
            }

            if (GeneratedDocuments.IsGenerated(relPath))
            {
                continue;
            }

            var id = symbol.GetDocumentationCommentId();
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var doc = solution.GetDocument(location.SourceTree);
            hits.Add(new RoslynSymbolMatch(
                SymbolId: id,
                Kind: symbol.Kind.ToString(),
                Name: symbol.Name,
                DisplayName: symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                ProjectName: doc?.Project.Name ?? string.Empty,
                RelativePath: relPath,
                Line: location.GetLineSpan().StartLinePosition.Line + 1));
        }

        return [.. hits
            .OrderBy(h => string.Equals(h.Name, query, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(static h => h.Kind == nameof(SymbolKind.NamedType) ? 0 : 1)
            .ThenBy(static h => h.Name, StringComparer.Ordinal)
            .Take(clamped)];
    }

    public async Task<RoslynOutlineNode[]> OutlineAsync(string worktreeRoot, string relativePath, CancellationToken ct = default)
    {
        var normalizedRoot = DevBoxRoslynWorkspaceLoader.NormalizeRoot(worktreeRoot);
        var (relPath, fullPath) = DevBoxRoslynWorkspaceLoader.ResolveConfinedPath(normalizedRoot, relativePath, csharpOnly: true);

        using var loaded = await _loader.LoadAsync(normalizedRoot, ct).ConfigureAwait(false);
        var solution = loaded.Workspace.CurrentSolution;
        var docId = solution.GetDocumentIdsWithFilePath(fullPath).FirstOrDefault();
        if (docId is null)
        {
            throw new FileNotFoundException($"C# file '{relPath}' was not found in the workspace.", relPath);
        }

        var document = solution.GetDocument(docId)!;
        var root = await document.GetSyntaxRootAsync(ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"'{relPath}' has no syntax tree.");
        var model = await document.GetSemanticModelAsync(ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"'{relPath}' has no semantic model.");

        var nodes = new List<RoslynOutlineNode>();
        foreach (var member in root.DescendantNodes().OfType<MemberDeclarationSyntax>())
        {
            if (member is BaseNamespaceDeclarationSyntax)
            {
                continue;
            }

            IEnumerable<ISymbol> declared = member is BaseFieldDeclarationSyntax field
                ? field.Declaration.Variables.Select(v => model.GetDeclaredSymbol(v, ct)).OfType<ISymbol>()
                : (model.GetDeclaredSymbol(member, ct) is { } sym ? [sym] : []);

            foreach (var symbol in declared)
            {
                if (symbol.GetDocumentationCommentId() is not { } id)
                {
                    continue;
                }

                var depth = member.Ancestors().Count(static a => a is TypeDeclarationSyntax);
                var line = member.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                nodes.Add(new RoslynOutlineNode(id, symbol.Kind.ToString(), ExtractSignature(member), line, depth));
            }
        }

        return [.. nodes];
    }

    public async Task<RoslynCallerMatch[]> CallersOfAsync(string worktreeRoot, string symbolId, int limit = 50, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbolId);
        var clamped = Math.Clamp(limit, 1, 200);
        using var loaded = await _loader.LoadAsync(worktreeRoot, ct).ConfigureAwait(false);
        var solution = loaded.Workspace.CurrentSolution;

        ISymbol? target = null;
        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync(ct).ConfigureAwait(false);
            if (compilation is not null
                && DocumentationCommentId.GetFirstSymbolForDeclarationId(symbolId, compilation) is { } resolved
                && resolved.Locations.Any(static l => l.IsInSource))
            {
                target = resolved;
                break;
            }
        }

        if (target is null)
        {
            return [];
        }

        var callers = await SymbolFinder.FindCallersAsync(target, solution, ct).ConfigureAwait(false);
        var hits = new List<RoslynCallerMatch>();
        foreach (var caller in callers)
        {
            foreach (var loc in caller.Locations.Where(static l => l.IsInSource))
            {
                var filePath = loc.SourceTree?.FilePath;
                var relPath = filePath is not null && loaded.DocumentRelativePaths.TryGetValue(filePath, out var mapped)
                    ? mapped
                    : (filePath ?? string.Empty);

                hits.Add(new RoslynCallerMatch(
                    CallerSymbolId: caller.CallingSymbol.GetDocumentationCommentId() ?? caller.CallingSymbol.Name,
                    CallerDisplayName: caller.CallingSymbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                    RelativePath: relPath,
                    Line: loc.GetLineSpan().StartLinePosition.Line + 1,
                    ProjectName: solution.GetDocument(loc.SourceTree)?.Project.Name ?? string.Empty));
            }
        }

        return [.. hits
            .OrderBy(static h => h.RelativePath, StringComparer.Ordinal)
            .ThenBy(static h => h.Line)
            .Take(clamped)];
    }

    public async Task<RoslynDiagnosticEntry[]> DiagnosticsAsync(
        string worktreeRoot,
        string? relativePath = null,
        string? projectName = null,
        int limit = 100,
        CancellationToken ct = default)
    {
        var clamped = Math.Clamp(limit, 1, 500);
        var normalizedRoot = DevBoxRoslynWorkspaceLoader.NormalizeRoot(worktreeRoot);
        using var loaded = await _loader.LoadAsync(normalizedRoot, ct).ConfigureAwait(false);
        return await CollectDiagnosticsAsync(loaded, normalizedRoot, relativePath, projectName, clamped, ct).ConfigureAwait(false);
    }

    public async Task<RoslynWorktreeEditResult> ApplyEditsAsync(
        string worktreeRoot,
        IReadOnlyList<RoslynWorktreeEdit> edits,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(edits);
        var normalizedRoot = DevBoxRoslynWorkspaceLoader.NormalizeRoot(worktreeRoot);
        if (edits.Count == 0)
        {
            return new RoslynWorktreeEditResult(true, [], [], string.Empty, "No edits requested.");
        }

        var staged = new Dictionary<string, (string FullPath, string Original, string Updated)>(StringComparer.Ordinal);
        for (var i = 0; i < edits.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var edit = edits[i];
            var (relPath, fullPath) = DevBoxRoslynWorkspaceLoader.ResolveConfinedPath(normalizedRoot, edit.RelativePath, csharpOnly: false);

            string originalOnDisk;
            string beforeEdit;
            if (staged.TryGetValue(relPath, out var existing))
            {
                originalOnDisk = existing.Original;
                beforeEdit = existing.Updated;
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
                var fileExists = File.Exists(fullPath) || staged.ContainsKey(relPath);
                var updated = ApplySingleEdit(edit, relPath, beforeEdit, fileExists);
                if (relPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    var syntaxTree = CSharpSyntaxTree.ParseText(updated, ParseOptions, path: relPath, cancellationToken: ct);
                    var syntaxErrors = syntaxTree.GetDiagnostics(ct)
                        .Where(static d => d.Severity == DiagnosticSeverity.Error)
                        .Select(d =>
                        {
                            var span = d.Location.GetLineSpan().StartLinePosition;
                            return new RoslynDiagnosticEntry(
                                d.Id,
                                d.Severity.ToString(),
                                d.GetMessage(CultureInfo.InvariantCulture),
                                relPath,
                                span.Line + 1,
                                span.Character + 1,
                                IsSemantic: false);
                        })
                        .ToArray();

                    if (syntaxErrors.Length > 0)
                    {
                        return new RoslynWorktreeEditResult(
                            false,
                            [],
                            syntaxErrors,
                            string.Empty,
                            $"Edit {i + 1} ({edit.Kind} on '{relPath}') produced C# syntax error {syntaxErrors[0].Id} at line {syntaxErrors[0].Line}: {syntaxErrors[0].Message}");
                    }
                }

                staged[relPath] = (fullPath, originalOnDisk, updated);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                logger?.LogDebug(ex, "DevBox Roslyn edit {Index} on '{Path}' failed.", i + 1, relPath);
                return new RoslynWorktreeEditResult(false, [], [], string.Empty, $"Edit {i + 1} ({edit.Kind} on '{relPath}') failed: {ex.Message}");
            }
        }

        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var touched = new List<string>(staged.Count);
        var diffBuilder = new StringBuilder();
        foreach (var (relPath, entry) in staged.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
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

        var diagnostics = touched.Count == 0
            ? []
            : await DiagnosticsAsync(normalizedRoot, relativePath: null, projectName: null, limit: 200, ct).ConfigureAwait(false);
        var touchedSet = touched.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var relevant = diagnostics.Where(d => touchedSet.Contains(d.RelativePath)).ToArray();
        var errorCount = relevant.Count(static d => string.Equals(d.Severity, nameof(DiagnosticSeverity.Error), StringComparison.Ordinal));

        return new RoslynWorktreeEditResult(
            Succeeded: errorCount == 0,
            TouchedFiles: [.. touched],
            Diagnostics: relevant,
            Diff: diffBuilder.ToString(),
            Detail: errorCount > 0 ? $"Post-edit semantic compilation reported {errorCount} error(s)." : null);
    }

    private static async Task<RoslynDiagnosticEntry[]> CollectDiagnosticsAsync(
        DevBoxRoslynWorkspaceLoader.LoadedDevBoxSolution loaded,
        string rootNormalized,
        string? relativePath,
        string? projectName,
        int limit,
        CancellationToken ct)
    {
        var solution = loaded.Workspace.CurrentSolution;

        var entries = new List<RoslynDiagnosticEntry>();

        if (!string.IsNullOrWhiteSpace(relativePath))
        {
            var normalizedRel = relativePath.Trim().Replace('\\', '/');
            var doc = solution.Projects
                .SelectMany(static p => p.Documents)
                .FirstOrDefault(d => d.FilePath is not null
                    && loaded.DocumentRelativePaths.TryGetValue(d.FilePath, out var mapped)
                    && string.Equals(mapped, normalizedRel, StringComparison.OrdinalIgnoreCase));

            if (doc is null)
            {
                return [];
            }

            var model = await doc.GetSemanticModelAsync(ct).ConfigureAwait(false);
            if (model is null)
            {
                return [];
            }

            foreach (var diag in model.GetDiagnostics(cancellationToken: ct))
            {
                if (diag.Severity < DiagnosticSeverity.Warning)
                {
                    continue;
                }

                entries.Add(ToEntry(diag, normalizedRel, loaded.DocumentRelativePaths, rootNormalized));
            }
        }
        else
        {
            var projects = string.IsNullOrWhiteSpace(projectName)
                ? solution.Projects
                : solution.Projects.Where(p => string.Equals(p.Name, projectName.Trim(), StringComparison.OrdinalIgnoreCase));

            foreach (var project in projects)
            {
                ct.ThrowIfCancellationRequested();
                var compilation = await project.GetCompilationAsync(ct).ConfigureAwait(false);
                if (compilation is null)
                {
                    continue;
                }

                foreach (var diag in compilation.GetDiagnostics(ct))
                {
                    if (diag.Severity < DiagnosticSeverity.Warning)
                    {
                        continue;
                    }

                    var fallback = project.FilePath is not null && loaded.DocumentRelativePaths.TryGetValue(project.FilePath, out var pRel)
                        ? pRel
                        : project.Name;
                    var entry = ToEntry(diag, fallback, loaded.DocumentRelativePaths, rootNormalized);
                    if (entry.RelativePath.EndsWith("__DevBoxImplicitUsings.g.cs", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    entries.Add(entry);
                }
            }
        }

        return [.. entries
            .OrderBy(static d => string.Equals(d.Severity, nameof(DiagnosticSeverity.Error), StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(static d => d.RelativePath, StringComparer.Ordinal)
            .ThenBy(static d => d.Line)
            .Take(limit)];
    }

    private static RoslynDiagnosticEntry ToEntry(
        Diagnostic diagnostic,
        string fallbackPath,
        IReadOnlyDictionary<string, string> relMap,
        string rootNormalized)
    {
        if (!diagnostic.Location.IsInSource)
        {
            return new RoslynDiagnosticEntry(
                diagnostic.Id,
                diagnostic.Severity.ToString(),
                diagnostic.GetMessage(CultureInfo.InvariantCulture),
                fallbackPath,
                0,
                0,
                IsSemantic: true);
        }

        var span = diagnostic.Location.GetLineSpan();
        var filePath = diagnostic.Location.SourceTree?.FilePath ?? fallbackPath;
        var rel = relMap.TryGetValue(filePath, out var mapped)
            ? mapped
            : (PathConfinement.IsInside(filePath, rootNormalized)
                ? DevBoxRoslynWorkspaceLoader.ToRelativeSlash(rootNormalized, filePath)
                : filePath);
        return new RoslynDiagnosticEntry(
            diagnostic.Id,
            diagnostic.Severity.ToString(),
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            rel,
            span.StartLinePosition.Line + 1,
            span.StartLinePosition.Character + 1,
            IsSemantic: true);
    }

    private static string ApplySingleEdit(RoslynWorktreeEdit edit, string relPath, string currentSource, bool fileExists)
    {
        switch (edit.Kind)
        {
            case RoslynWorktreeEditKind.ReplaceFileText:
                return edit.Source ?? throw new ArgumentException("Source is required for ReplaceFileText.", nameof(edit));

            case RoslynWorktreeEditKind.ReplaceLineRange:
                {
                    if (!fileExists)
                    {
                        throw new InvalidOperationException($"File '{relPath}' does not exist.");
                    }

                    var start = edit.StartLine ?? throw new ArgumentException("StartLine is required.", nameof(edit));
                    var end = edit.EndLine ?? start;
                    if (start < 1 || end < start)
                    {
                        throw new ArgumentException($"Invalid line range {start}..{end}.", nameof(edit));
                    }

                    var lines = currentSource.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
                    if (start > lines.Count + 1)
                    {
                        throw new ArgumentException($"StartLine {start} is beyond file length ({lines.Count}).", nameof(edit));
                    }

                    var count = Math.Min(end - start + 1, Math.Max(0, lines.Count - (start - 1)));
                    lines.RemoveRange(start - 1, count);
                    var replacementLines = (edit.Source ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                    lines.InsertRange(start - 1, replacementLines);
                    return string.Join('\n', lines);
                }

            case RoslynWorktreeEditKind.CreateTypeFile:
                return CSharpAstEditor.CreateTypeFile(
                    ParseOptions,
                    edit.NamespaceName,
                    edit.TypeKind,
                    edit.TypeName,
                    edit.BaseTypes,
                    edit.Source,
                    edit.MemberName);

            case RoslynWorktreeEditKind.AddUsing:
                return CSharpAstEditor.AddUsing(
                    ParseOptions,
                    relPath,
                    currentSource,
                    fileExists,
                    edit.NamespaceName);

            case RoslynWorktreeEditKind.AddOrReplaceMember:
                return CSharpAstEditor.AddOrReplaceMember(
                    ParseOptions,
                    relPath,
                    currentSource,
                    fileExists,
                    edit.TypeName,
                    edit.MemberName,
                    edit.Source);

            case RoslynWorktreeEditKind.RemoveMember:
                return CSharpAstEditor.RemoveMember(
                    ParseOptions,
                    relPath,
                    currentSource,
                    fileExists,
                    edit.TypeName,
                    edit.MemberName);

            default:
                throw new InvalidOperationException($"Unsupported C# edit kind '{edit.Kind}'.");
        }
    }

    private static string ExtractSignature(MemberDeclarationSyntax node)
    {
        var end = node switch
        {
            TypeDeclarationSyntax type when type.OpenBraceToken.IsKind(SyntaxKind.OpenBraceToken) => type.OpenBraceToken.SpanStart,
            BaseMethodDeclarationSyntax method => method.Body?.SpanStart ?? method.ExpressionBody?.SpanStart ?? method.Span.End,
            PropertyDeclarationSyntax property => property.AccessorList?.SpanStart ?? property.ExpressionBody?.SpanStart ?? property.Span.End,
            IndexerDeclarationSyntax indexer => indexer.AccessorList?.SpanStart ?? indexer.ExpressionBody?.SpanStart ?? indexer.Span.End,
            EventDeclarationSyntax @event => @event.AccessorList?.SpanStart ?? @event.Span.End,
            _ => node.Span.End,
        };
        var text = node.SyntaxTree.GetText().ToString(TextSpan.FromBounds(node.SpanStart, end));
        return string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimEnd(';').Trim();
    }

    private static string RequireNonBlank(string? value, string paramName)
        => string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"{paramName} is required.", paramName)
            : value.Trim();
}
