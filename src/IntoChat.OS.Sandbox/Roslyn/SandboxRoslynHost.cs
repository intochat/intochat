using System.Security;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Bdd;
using IntoChat.OS.Sandbox.Compiler;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Sandbox.Roslyn;

/// <summary>
/// Out-of-process Roslyn, MSBuild, CodeGraph, Worktree, and DevBox workspace host inside <c>IntoChat.OS.Sandbox</c>
/// (<c>POST /roslyn/{operation}</c>), enforcing <see cref="PathConfinement"/> against allowed workspace roots.
/// Also implements <see cref="IRoslynSandboxBridge"/> directly for deterministic in-process <c>TestOS</c> unit tests.
/// </summary>
internal sealed class SandboxRoslynHost : IRoslynSandboxBridge, IDisposable
{
    private readonly SolutionWorkspace _workspace;
    private readonly ChangeSetEditor _editor;
    private readonly SolutionFileWatcher _watcher;
    private readonly CodeGraphService _defaultCodeGraph;
    private readonly WorktreeRoslynAnalyzer _worktreeAnalyzer;
    private readonly DevBoxRoslynService _devBoxService;
    private readonly SandboxScriptCompiler _scriptCompiler;
    private readonly SandboxRuleExecutor _ruleExecutor;
    private readonly IOptions<RoslynModuleOptions> _options;
    private readonly string[] _explicitSandboxRoots;

    public SandboxRoslynHost(
        IOptions<RoslynModuleOptions>? options = null,
        ISolutionLoader? solutionLoader = null,
        TimeProvider? clock = null,
        ILoggerFactory? loggerFactory = null,
        string[]? explicitSandboxRoots = null,
        SandboxScriptCompiler? scriptCompiler = null,
        SandboxRuleExecutor? ruleExecutor = null)
    {
        var logFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _options = options ?? Options.Create(new RoslynModuleOptions());
        var loader = solutionLoader ?? new MSBuildSolutionLoader();
        _workspace = new SolutionWorkspace(loader, logFactory.CreateLogger<SolutionWorkspace>());
        var fixes = new CodeFixCatalog();
        _editor = new ChangeSetEditor(fixes, logFactory.CreateLogger<ChangeSetEditor>());
        _watcher = new SolutionFileWatcher(_workspace, clock ?? TimeProvider.System, logFactory.CreateLogger<SolutionFileWatcher>());
        _workspace.Opened = path =>
        {
            var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                _watcher.Start(dir);
            }
        };
        _defaultCodeGraph = new CodeGraphService(_options);
        _worktreeAnalyzer = new WorktreeRoslynAnalyzer();
        _devBoxService = new DevBoxRoslynService(logFactory.CreateLogger<DevBoxRoslynService>());
        _scriptCompiler = scriptCompiler ?? SandboxScriptCompiler.Shared;
        _ruleExecutor = ruleExecutor ?? new SandboxRuleExecutor(_scriptCompiler);
        _explicitSandboxRoots = NormalizeRoots(explicitSandboxRoots ?? ParseConfiguredSandboxRoots());
    }

    internal SolutionWorkspace Workspace => _workspace;

    public async Task<IResult> DispatchHttpAsync(string operation, HttpContext http, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(http);

        try
        {
            return await ExecuteHttpOperationAsync(operation.Trim(), http, ct).ConfigureAwait(false);
        }
        catch (WorkspaceNotReadyException notReady)
        {
            return Results.Json(
                new RoslynWireErrorResponse(notReady.Message, nameof(WorkspaceNotReadyException)),
                RoslynWireJsonContext.Default.RoslynWireErrorResponse,
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (UnauthorizedAccessException denied)
        {
            return Results.Json(
                new RoslynWireErrorResponse(denied.Message, nameof(UnauthorizedAccessException)),
                RoslynWireJsonContext.Default.RoslynWireErrorResponse,
                statusCode: StatusCodes.Status403Forbidden);
        }
        catch (SecurityException sec)
        {
            return Results.Json(
                new RoslynWireErrorResponse(sec.Message, nameof(SecurityException)),
                RoslynWireJsonContext.Default.RoslynWireErrorResponse,
                statusCode: StatusCodes.Status403Forbidden);
        }
        catch (DirectoryNotFoundException dirMissing)
        {
            return Results.Json(
                new RoslynWireErrorResponse(dirMissing.Message, nameof(DirectoryNotFoundException)),
                RoslynWireJsonContext.Default.RoslynWireErrorResponse,
                statusCode: StatusCodes.Status404NotFound);
        }
        catch (FileNotFoundException fileMissing)
        {
            return Results.Json(
                new RoslynWireErrorResponse(fileMissing.Message, nameof(FileNotFoundException)),
                RoslynWireJsonContext.Default.RoslynWireErrorResponse,
                statusCode: StatusCodes.Status404NotFound);
        }
        catch (ArgumentException badArg)
        {
            return Results.Json(
                new RoslynWireErrorResponse(badArg.Message, nameof(ArgumentException)),
                RoslynWireJsonContext.Default.RoslynWireErrorResponse,
                statusCode: StatusCodes.Status400BadRequest);
        }
        catch (InvalidOperationException invalidOp)
        {
            return Results.Json(
                new RoslynWireErrorResponse(invalidOp.Message, nameof(InvalidOperationException)),
                RoslynWireJsonContext.Default.RoslynWireErrorResponse,
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }
    }

    public async Task<TResponse> CallRoslynAsync<TRequest, TResponse>(
        string operation,
        TRequest request,
        JsonTypeInfo<TRequest> requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(requestTypeInfo);
        ArgumentNullException.ThrowIfNull(responseTypeInfo);

        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(request, requestTypeInfo);
        var responseBytes = await ExecuteBytesOperationAsync(operation.Trim(), payloadBytes, ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(responseBytes, responseTypeInfo)
            ?? throw new InvalidOperationException($"Roslyn operation '{operation}' produced a null response.");
    }

    public Task<CompileScriptWireResponse> CompileBehaviorAsync(
        CompileScriptWireRequest request,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_scriptCompiler.Compile(request));
    }

    public Task<EvaluateRuleWireResponse> EvaluateRuleAsync(
        EvaluateRuleWireRequest request,
        CancellationToken ct = default)
        => _ruleExecutor.EvaluateAsync(request, ct);

    public Task<VerifySkillWireResponse> VerifySkillAsync(
        VerifySkillWireRequest request,
        CancellationToken ct = default)
        => SandboxSkillVerifier.VerifyAsync(request, this, ct: ct);

    public void Dispose()
    {
        _ruleExecutor.Dispose();
        _watcher.Dispose();
        _workspace.Dispose();
    }

    private async Task<IResult> ExecuteHttpOperationAsync(string operation, HttpContext http, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await http.Request.Body.CopyToAsync(ms, ct).ConfigureAwait(false);
        var responseBytes = await ExecuteBytesOperationAsync(operation, ms.ToArray(), ct).ConfigureAwait(false);
        return Results.Bytes(responseBytes, "application/json; charset=utf-8");
    }

    private async Task<byte[]> ExecuteBytesOperationAsync(string operation, byte[] payload, CancellationToken ct)
    {
        switch (operation)
        {
            case RoslynBridgeOperations.WorkspaceOpen:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.RoslynWorkspaceOpenWireRequest);
                    var confinedPath = EnsurePathConfined(req.SolutionPath);
                    await _workspace.BeginOpenAsync(confinedPath).ConfigureAwait(false);
                    return Serialize(ToStatusWire(_workspace.Status), RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse);
                }

            case RoslynBridgeOperations.WorkspaceReload:
                {
                    await _workspace.BeginReloadAsync().ConfigureAwait(false);
                    return Serialize(ToStatusWire(_workspace.Status), RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse);
                }

            case RoslynBridgeOperations.WorkspaceStatus:
                return Serialize(ToStatusWire(_workspace.Status), RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse);

            case RoslynBridgeOperations.WorkspaceFindSymbols:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.SymbolSearch);
                    var res = await _workspace.FindSymbolsAsync(req, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.SymbolSearchResult);
                }

            case RoslynBridgeOperations.WorkspaceReferences:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.ReferenceSearch);
                    var res = await _workspace.ReferencesAsync(req, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.ReferenceSearchResult);
                }

            case RoslynBridgeOperations.WorkspaceDiagnostics:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.DiagnosticsQuery);
                    var res = await _workspace.DiagnosticsAsync(req, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.DiagnosticsResult);
                }

            case RoslynBridgeOperations.WorkspaceMap:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.MapQuery);
                    var res = await _workspace.MapAsync(req, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.SolutionMap);
                }

            case RoslynBridgeOperations.WorkspaceSkeleton:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.SkeletonQuery);
                    var res = await _workspace.SkeletonAsync(req, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.Skeleton);
                }

            case RoslynBridgeOperations.WorkspaceMember:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.MemberQuery);
                    var res = await _workspace.MemberAsync(req, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.MemberSource);
                }

            case RoslynBridgeOperations.WorkspaceCallers:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.CallersQuery);
                    var res = await _workspace.CallersAsync(req, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.CallersResult);
                }

            case RoslynBridgeOperations.WorkspaceImplementations:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.ImplementationsQuery);
                    var res = await _workspace.ImplementationsAsync(req, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.SymbolSearchResult);
                }

            case RoslynBridgeOperations.WorkspaceDerived:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.DerivedQuery);
                    var res = await _workspace.DerivedAsync(req, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.SymbolSearchResult);
                }

            case RoslynBridgeOperations.WorkspaceCheckEdits:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.RoslynEditSetWireRequest);
                    var outcome = await _workspace.QueryAsync((solution, token) => _editor.ApplyAsync(solution, req.Edits ?? [], token), ct).ConfigureAwait(false);
                    var check = new EditCheck(outcome.Diagnostics, outcome.Diff, outcome.FailingEdit, outcome.Detail, outcome.HasErrors);
                    return Serialize(check, RoslynWireJsonContext.Default.EditCheck);
                }

            case RoslynBridgeOperations.WorkspaceCommitEdits:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.RoslynEditSetWireRequest);
                    var edits = req.Edits ?? [];
                    EditOutcome? applied = null;
                    EditCommit commit;
                    try
                    {
                        var committed = await _workspace.CommitAsync(async (solution, token) =>
                        {
                            applied = await _editor.ApplyAsync(solution, edits, token).ConfigureAwait(false);
                            if (applied.HasErrors)
                            {
                                throw new InvalidOperationException(applied.Detail ?? "the change set has errors");
                            }

                            return applied.Changed;
                        }, ct).ConfigureAwait(false);
                        commit = new EditCommit(applied!.Diagnostics, applied.Diff, committed.WrittenPaths, committed.SnapshotVersion, null, false);
                    }
                    catch (InvalidOperationException error) when (applied is { HasErrors: true })
                    {
                        commit = new EditCommit(applied.Diagnostics, applied.Diff, [], 0, error.Message, true);
                    }

                    return Serialize(commit, RoslynWireJsonContext.Default.EditCommit);
                }

            case RoslynBridgeOperations.CodeGraphIndex:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.CodeGraphIndexWireRequest);
                    var svc = ResolveCodeGraph(req.AllowedRoots, req.Repositories);
                    var res = await svc.IndexRepositoryAsync(req.RepositoryPathOrId, req.Force, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.CodeIndexStatus);
                }

            case RoslynBridgeOperations.CodeGraphSearch:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.CodeGraphSearchWireRequest);
                    var svc = ResolveCodeGraph(req.AllowedRoots, req.Repositories);
                    var res = await svc.SearchSymbolsAsync(req.RepositoryPathOrId, req.Query, req.Limit, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.CodeSymbolSearchResult);
                }

            case RoslynBridgeOperations.CodeGraphOutline:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.CodeGraphOutlineWireRequest);
                    var svc = ResolveCodeGraph(req.AllowedRoots, req.Repositories);
                    var res = await svc.FileOutlineAsync(req.RepositoryPathOrId, req.RelativeFilePath, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.CodeFileOutline);
                }

            case RoslynBridgeOperations.CodeGraphCallers:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.CodeGraphCallersWireRequest);
                    var svc = ResolveCodeGraph(req.AllowedRoots, req.Repositories);
                    var res = await svc.FindCallersAsync(req.RepositoryPathOrId, req.SymbolName, req.Limit, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.CodeCallersResult);
                }

            case RoslynBridgeOperations.WorktreeInspectSymbols:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.WorktreeInspectSymbolsWireRequest);
                    var root = EnsurePathConfined(req.WorktreeRoot);
                    var res = (await _worktreeAnalyzer.InspectSymbolsAsync(root, req.RelativeFilter, ct).ConfigureAwait(false)).ToArray();
                    return Serialize(res, RoslynWireJsonContext.Default.WorktreeSymbolInfoArray);
                }

            case RoslynBridgeOperations.WorktreeAnalyze:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.WorktreeAnalyzeWireRequest);
                    var root = EnsurePathConfined(req.WorktreeRoot);
                    var res = (await _worktreeAnalyzer.AnalyzeAsync(root, req.RelativePaths, ct).ConfigureAwait(false)).ToArray();
                    return Serialize(res, RoslynWireJsonContext.Default.WorktreeDiagnosticArray);
                }

            case RoslynBridgeOperations.WorktreeApplyEdits:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.WorktreeApplyEditsWireRequest);
                    var root = EnsurePathConfined(req.WorktreeRoot);
                    var res = await _worktreeAnalyzer.ApplyEditsAsync(root, req.Edits ?? [], ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.WorktreeEditSummary);
                }

            case RoslynBridgeOperations.DevBoxState:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.DevBoxRootWireRequest);
                    var root = EnsurePathConfined(req.WorktreeRoot);
                    var res = await _devBoxService.GetStateAsync(root, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.RoslynSolutionStateSnapshot);
                }

            case RoslynBridgeOperations.DevBoxSearch:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.DevBoxSearchWireRequest);
                    var root = EnsurePathConfined(req.WorktreeRoot);
                    var res = await _devBoxService.SearchSymbolsAsync(root, req.Query, req.Limit, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.RoslynSymbolMatchArray);
                }

            case RoslynBridgeOperations.DevBoxOutline:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.DevBoxOutlineWireRequest);
                    var root = EnsurePathConfined(req.WorktreeRoot);
                    var res = await _devBoxService.OutlineAsync(root, req.RelativePath, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.RoslynOutlineNodeArray);
                }

            case RoslynBridgeOperations.DevBoxCallers:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.DevBoxCallersWireRequest);
                    var root = EnsurePathConfined(req.WorktreeRoot);
                    var res = await _devBoxService.CallersOfAsync(root, req.SymbolId, req.Limit, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.RoslynCallerMatchArray);
                }

            case RoslynBridgeOperations.DevBoxDiagnostics:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.DevBoxDiagnosticsWireRequest);
                    var root = EnsurePathConfined(req.WorktreeRoot);
                    var res = await _devBoxService.DiagnosticsAsync(root, req.RelativePath, req.ProjectName, req.Limit, ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.RoslynDiagnosticEntryArray);
                }

            case RoslynBridgeOperations.DevBoxApplyEdits:
                {
                    var req = Deserialize(payload, RoslynWireJsonContext.Default.DevBoxApplyEditsWireRequest);
                    var root = EnsurePathConfined(req.WorktreeRoot);
                    var res = await _devBoxService.ApplyEditsAsync(root, req.Edits ?? [], ct).ConfigureAwait(false);
                    return Serialize(res, RoslynWireJsonContext.Default.RoslynWorktreeEditResult);
                }

            default:
                throw new ArgumentException($"Unknown Roslyn sandbox operation '{operation}'.", nameof(operation));
        }
    }

    private CodeGraphService ResolveCodeGraph(string[]? requestAllowedRoots, Dictionary<string, string>? requestRepositories)
    {
        var hasCustom = (requestAllowedRoots is { Length: > 0 }) || (requestRepositories is { Count: > 0 });
        if (!hasCustom && _explicitSandboxRoots.Length == 0)
        {
            return _defaultCodeGraph;
        }

        var current = _options.Value;
        var mergedRoots = new List<string>();
        if (_explicitSandboxRoots.Length > 0)
        {
            mergedRoots.AddRange(_explicitSandboxRoots);
        }

        if (requestAllowedRoots is { Length: > 0 })
        {
            foreach (var r in requestAllowedRoots)
            {
                if (!string.IsNullOrWhiteSpace(r))
                {
                    var confined = EnsurePathConfined(r);
                    mergedRoots.Add(confined);
                }
            }
        }
        else if (current.AllowedRoots is { Length: > 0 })
        {
            foreach (var r in current.AllowedRoots)
            {
                if (!string.IsNullOrWhiteSpace(r))
                {
                    mergedRoots.Add(EnsurePathConfined(r));
                }
            }
        }

        var mergedRepos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in current.Repositories)
        {
            if (!string.IsNullOrWhiteSpace(kv.Value))
            {
                mergedRepos[kv.Key] = EnsurePathConfined(kv.Value);
            }
        }

        if (requestRepositories is not null)
        {
            foreach (var kv in requestRepositories)
            {
                if (!string.IsNullOrWhiteSpace(kv.Value))
                {
                    mergedRepos[kv.Key] = EnsurePathConfined(kv.Value);
                }
            }
        }

        return new CodeGraphService(Options.Create(new RoslynModuleOptions
        {
            WorkspaceKey = current.WorkspaceKey,
            SolutionPath = current.SolutionPath,
            AllowedRoots = [.. mergedRoots],
            Repositories = mergedRepos,
        }));
    }

    private string EnsurePathConfined(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            throw new ArgumentException("solution path is blank", nameof(rawPath));
        }

        var fullPath = Path.GetFullPath(rawPath.Trim());
        if (_explicitSandboxRoots.Length == 0)
        {
            return fullPath;
        }

        var matchedRoot = _explicitSandboxRoots.FirstOrDefault(root => PathConfinement.IsInside(fullPath, root))
            ?? throw new UnauthorizedAccessException($"Path '{rawPath}' is outside the sandbox worker's allowed workspace roots.");

        try
        {
            PathConfinement.RequireNoLinksBelow(matchedRoot, fullPath);
        }
        catch (ConfinementDenied denied)
        {
            throw new UnauthorizedAccessException($"Path '{rawPath}' escapes allowed workspace root via link.", denied);
        }

        return fullPath;
    }

    private static RoslynWorkspaceStatusWireResponse ToStatusWire(WorkspaceStatus status)
        => new(status.Phase, status.SolutionPath, status.ProjectCount, status.DocumentCount, status.Detail, status.ReloadNeeded);

    private static T Deserialize<T>(byte[] utf8Json, JsonTypeInfo<T> typeInfo)
        => JsonSerializer.Deserialize(utf8Json, typeInfo)
            ?? throw new ArgumentException($"Invalid JSON payload for '{typeof(T).Name}'.");

    private static byte[] Serialize<T>(T value, JsonTypeInfo<T> typeInfo)
        => JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);

    private static string[] ParseConfiguredSandboxRoots()
    {
        var raw = Environment.GetEnvironmentVariable("SANDBOX_WORKSPACE_ROOTS");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return raw.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static string[] NormalizeRoots(string[] roots)
        => [.. roots
            .Where(static r => !string.IsNullOrWhiteSpace(r))
            .Select(static r => Path.TrimEndingDirectorySeparator(Path.GetFullPath(r)))
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)];
}
