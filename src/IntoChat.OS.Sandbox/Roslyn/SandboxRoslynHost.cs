using System.Security;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Compiler;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Sandbox.Roslyn;

internal sealed class SandboxRoslynHost : IRoslynSandboxBridge, IDisposable
{
    private readonly WorkspaceEngine _workspace;
    private readonly SyntaxEditService _editor;
    private readonly SolutionFileWatcher _watcher;
    private readonly CodeGraphIndexService _defaultCodeGraph;
    private readonly WorktreeRoslynAdapter _worktreeAdapter;
    private readonly DevBoxRoslynAdapter _devBoxAdapter;
    private readonly SandboxScriptCompiler _scriptCompiler;
    private readonly SandboxRuleExecutor _ruleExecutor;
    private readonly IOptions<RoslynModuleOptions> _options;
    private readonly string[] _explicitSandboxRoots;

    public SandboxRoslynHost(
        IOptions<RoslynModuleOptions>? options = null,
        MSBuildSolutionLoader? solutionLoader = null,
        TimeProvider? clock = null,
        ILoggerFactory? loggerFactory = null,
        string[]? explicitSandboxRoots = null,
        SandboxScriptCompiler? scriptCompiler = null,
        SandboxRuleExecutor? ruleExecutor = null)
    {
        var logFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _options = options ?? Options.Create(new RoslynModuleOptions());
        var loader = solutionLoader ?? new MSBuildSolutionLoader();
        _workspace = new WorkspaceEngine(loader, logFactory.CreateLogger<WorkspaceEngine>());
        _editor = new SyntaxEditService(new CodeFixCatalog(), logFactory.CreateLogger<SyntaxEditService>());
        _watcher = new SolutionFileWatcher(_workspace, clock ?? TimeProvider.System, logFactory.CreateLogger<SolutionFileWatcher>());
        _workspace.Opened = StartWatcherFor;
        _defaultCodeGraph = new CodeGraphIndexService(_options);
        _worktreeAdapter = new WorktreeRoslynAdapter(loader);
        _devBoxAdapter = new DevBoxRoslynAdapter(loader, logFactory.CreateLogger<DevBoxRoslynAdapter>());
        _scriptCompiler = scriptCompiler ?? SandboxScriptCompiler.Shared;
        _ruleExecutor = ruleExecutor ?? new SandboxRuleExecutor(_scriptCompiler);
        _explicitSandboxRoots = NormalizeRoots(explicitSandboxRoots ?? ParseConfiguredSandboxRoots());
    }

    internal WorkspaceEngine Workspace => _workspace;
    internal DevBoxRoslynAdapter DevBox => _devBoxAdapter;

    public Task<IResult> DispatchHttpAsync(string operation, HttpContext http, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(http);
        if (!SandboxRoslynRoutes.HttpHandlers.TryGetValue(operation.Trim(), out var handler))
        {
            return Task.FromResult(Results.Json(
                new RoslynWireErrorResponse($"Unknown Roslyn operation '{operation}'.", nameof(NotSupportedException)),
                RoslynWireJsonContext.Default.RoslynWireErrorResponse,
                statusCode: StatusCodes.Status404NotFound));
        }

        return ExecuteHttpHandlerAsync(handler, http, ct);
    }

    internal async Task<IResult> ExecuteHttpHandlerAsync(
        Func<SandboxRoslynHost, HttpContext, CancellationToken, Task<IResult>> handler,
        HttpContext http,
        CancellationToken ct)
    {
        try
        {
            return await handler(this, http, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapHttpException(ex);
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
        if (!SandboxRoslynRoutes.InProcessHandlers.TryGetValue(operation.Trim(), out var handler))
        {
            throw new NotSupportedException($"Unknown Roslyn operation '{operation}'.");
        }

        var raw = await handler(this, request!, ct).ConfigureAwait(false);
        return (TResponse)raw;
    }

    public Task<CompileScriptWireResponse> CompileBehaviorAsync(CompileScriptWireRequest request, CancellationToken ct = default)
        => Task.FromResult(_scriptCompiler.Compile(request));

    public Task<EvaluateRuleWireResponse> EvaluateRuleAsync(EvaluateRuleWireRequest request, CancellationToken ct = default)
        => _ruleExecutor.EvaluateAsync(request, ct);

    internal async Task<RoslynWorkspaceStatusWireResponse> OpenWorkspaceAsync(RoslynWorkspaceOpenWireRequest req, CancellationToken ct)
    {
        var full = RequireAllowed(req.SolutionPath);
        await _workspace.BeginOpenAsync(full).ConfigureAwait(false);
        await _workspace.WhenReadyAsync(ct).ConfigureAwait(false);
        return ReadStatus();
    }

    internal async Task<RoslynWorkspaceStatusWireResponse> ReloadWorkspaceAsync(CancellationToken ct)
    {
        await _workspace.BeginReloadAsync().ConfigureAwait(false);
        await _workspace.WhenReadyAsync(ct).ConfigureAwait(false);
        return ReadStatus();
    }

    internal RoslynWorkspaceStatusWireResponse ReadStatus()
    {
        var s = _workspace.Status;
        return new RoslynWorkspaceStatusWireResponse(s.Phase, s.SolutionPath, s.ProjectCount, s.DocumentCount, s.Detail, s.ReloadNeeded);
    }

    internal Task<EditCheck> CheckEditsAsync(RoslynEditSetWireRequest r, CancellationToken ct) => _editor.CheckAsync(_workspace, r.Edits, ct);
    internal Task<EditCommit> CommitEditsAsync(RoslynEditSetWireRequest r, CancellationToken ct) => _editor.CommitAsync(_workspace, r.Edits, ct);
    internal CodeGraphIndexService GraphFor(string[]? roots, Dictionary<string, string>? repos) => _defaultCodeGraph.WithOverrides(roots, repos);

    internal async Task<WorktreeSymbolInfo[]> WorktreeInspectAsync(WorktreeInspectSymbolsWireRequest r, CancellationToken ct)
        => [.. await _worktreeAdapter.InspectSymbolsAsync(RequireAllowed(r.WorktreeRoot), r.RelativeFilter, ct).ConfigureAwait(false)];

    internal async Task<WorktreeDiagnostic[]> WorktreeAnalyzeAsync(WorktreeAnalyzeWireRequest r, CancellationToken ct)
        => [.. await _worktreeAdapter.AnalyzeAsync(RequireAllowed(r.WorktreeRoot), r.RelativePaths, ct).ConfigureAwait(false)];

    internal Task<WorktreeEditSummary> WorktreeApplyAsync(WorktreeApplyEditsWireRequest r, CancellationToken ct)
        => _worktreeAdapter.ApplyEditsAsync(RequireAllowed(r.WorktreeRoot), r.Edits, ct);

    internal string RequireAllowed(string path)
    {
        var full = Path.GetFullPath(path);
        var roots = GetAllowedRoots();
        if (roots.Length == 0 || roots.Any(r => PathConfinement.IsInside(full, r)))
        {
            return full;
        }

        throw new UnauthorizedAccessException($"Path '{path}' is outside allowed sandbox workspace roots.");
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _devBoxAdapter.Dispose();
        _workspace.Dispose();
    }

    private void StartWatcherFor(string path)
    {
        var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            _watcher.Start(dir);
        }
    }

    private string[] GetAllowedRoots()
    {
        var list = new List<string>(_explicitSandboxRoots);
        foreach (var r in _options.Value.AllowedRoots)
        {
            if (!string.IsNullOrWhiteSpace(r))
            {
                list.Add(Path.GetFullPath(r));
            }
        }

        if (_workspace.Status.SolutionPath is { } sol)
        {
            var dir = Directory.Exists(sol) ? sol : Path.GetDirectoryName(sol);
            if (!string.IsNullOrEmpty(dir))
            {
                list.Add(Path.GetFullPath(dir));
            }
        }

        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static IResult MapHttpException(Exception ex)
    {
        var code = ex switch
        {
            WorkspaceNotReadyException => StatusCodes.Status409Conflict,
            UnauthorizedAccessException or SecurityException or ConfinementDenied => StatusCodes.Status403Forbidden,
            FileNotFoundException => StatusCodes.Status404NotFound,
            ArgumentException => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status500InternalServerError,
        };
        return Results.Json(new RoslynWireErrorResponse(ex.Message, ex.GetType().Name), RoslynWireJsonContext.Default.RoslynWireErrorResponse, statusCode: code);
    }

    private static string[] ParseConfiguredSandboxRoots()
    {
        var raw = Environment.GetEnvironmentVariable("SANDBOX_WORKSPACE_ROOTS");
        return string.IsNullOrWhiteSpace(raw) ? [] : raw.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static string[] NormalizeRoots(string[] roots)
        => [.. roots.Where(static r => !string.IsNullOrWhiteSpace(r)).Select(static r => Path.GetFullPath(r)).Distinct(StringComparer.OrdinalIgnoreCase)];
}
