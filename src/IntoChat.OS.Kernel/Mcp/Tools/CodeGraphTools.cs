using System.ComponentModel;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

/// <summary>
/// First-class MCP CodeGraph tools backed by <see cref="ICodeGraph"/> so agents and Ino
/// can index repositories, search symbols, inspect file outlines, and trace callers without external npx/MSBuild tooling.
/// </summary>
[McpServerToolType]
internal sealed class CodeGraphTools(INeuronProxies brain, McpCaller caller, ILogger<CodeGraphTools>? logger = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<CodeGraphTools>.Instance;

    private const string IndexName = "codegraph_index";
    private const string SearchName = "codegraph_search";
    private const string OutlineName = "codegraph_outline";
    private const string CallersName = "codegraph_callers";

    private ICodeGraph Graph(string tool)
    {
        var stamped = caller.Stamp(tool);
        if (GuestSurface.Is(stamped))
        {
            throw new UnauthorizedAccessException($"A guest session cannot use {tool}.");
        }

        return brain.Get<ICodeGraph>(new NeuronId(stamped.Brain, "roslyn.codegraph", ICodeGraph.DefaultKey));
    }

    [McpServerTool(Name = IndexName), Description("Build or incrementally refresh the CodeGraph index for an allowlisted repository.")]
    public Task<CallToolResult> Index(
        [Description("Allowlisted repository path, repository id, or folder name.")] string repository,
        [Description("Force an immediate filesystem scan even within the short cache window.")] bool force = false,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CodeGraphTools>(async () =>
        {
            var status = await Graph(IndexName).IndexRepository(repository, force, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(status, KernelMcpJsonContext.Default.CodeIndexStatus);
        }, _logger);

    [McpServerTool(Name = SearchName), Description("Search symbols (types, methods, properties, constants) in an allowlisted repository.")]
    public Task<CallToolResult> Search(
        [Description("Allowlisted repository path, repository id, or folder name.")] string repository,
        [Description("Symbol name or partial query.")] string query,
        [Description("Maximum number of symbol matches to return (1..200).")] int limit = 20,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CodeGraphTools>(async () =>
        {
            var result = await Graph(SearchName).SearchSymbols(repository, query, limit, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.CodeSymbolSearchResult);
        }, _logger);

    [McpServerTool(Name = OutlineName), Description("Read the structural member outline of a source file in an allowlisted repository.")]
    public Task<CallToolResult> Outline(
        [Description("Allowlisted repository path, repository id, or folder name.")] string repository,
        [Description("Repository-relative path to the source file.")] string relativeFilePath,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CodeGraphTools>(async () =>
        {
            var result = await Graph(OutlineName).FileOutline(repository, relativeFilePath, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.CodeFileOutline);
        }, _logger);

    [McpServerTool(Name = CallersName), Description("Find call sites invoking a symbol across an allowlisted repository.")]
    public Task<CallToolResult> Callers(
        [Description("Allowlisted repository path, repository id, or folder name.")] string repository,
        [Description("Symbol or method name to find callers for.")] string symbolName,
        [Description("Maximum number of caller matches to return (1..200).")] int limit = 20,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CodeGraphTools>(async () =>
        {
            var result = await Graph(CallersName).FindCallers(repository, symbolName, limit, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.CodeCallersResult);
        }, _logger);
}
