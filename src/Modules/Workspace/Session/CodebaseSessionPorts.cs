using System.Text.Json;
using IntoChat.OS.Capabilities.Storage.Confinement;
using IntoChat.OS.Confirmation;
using IntoChat.OS.Invocation;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Passenger;
using IntoChat.OS.Modules.Workspace.Entities;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.Session;

internal static class CodebaseSnapshots
{
    public const string Passenger = "passenger:";

    public static string PassengerOf(PassengerSession? session)
        => session is null || !session.Connected
            ? "passenger:none"
            : $"{Passenger}{session.Version}({session.ToolCount} tools)@{session.WorkspacePath}";
}

internal readonly record struct ConfirmationAnswer(bool Approved, bool Pending)
{
    public static ConfirmationAnswer Denied => new(false, false);
    public static ConfirmationAnswer ApprovedAnswer => new(true, false);
    public static ConfirmationAnswer Awaiting => new(false, true);
}

internal sealed class CodebaseSessionPorts(
    ILogger? logger,
    Func<Type, string, object?>? getter,
    Func<ConfirmationPlan, CancellationToken, Task<ConfirmationAnswer>>? confirm,
    Func<string, CancellationToken, Task<bool>>? worktreeFileExists,
    Func<string, CancellationToken, Task<bool>>? worktreeDelete)
{
    public IPassengerIde? Passenger => Optional<IPassengerIde>(IPassengerIde.DefaultKey);
    public IInoWorkbench? Workbench => Optional<IInoWorkbench>(IInoWorkbench.DefaultKey);
    public IOrchestrator? OrchestratorIndex => Optional<IOrchestrator>(IOrchestrator.IndexKey);
    public IOrchestrator? Orchestrator(string id) => Optional<IOrchestrator>(id);
    public ISourceControlEntity? SourceControl => Optional<ISourceControlEntity>(ISourceControlEntity.DefaultKey);

    public T? Optional<T>(string key) where T : class
    {
        try { return getter?.Invoke(typeof(T), key) as T; }
        catch (Exception error) when (error is InvalidOperationException or BindingException)
        {
            logger?.LogDebug(error, "{Contract} ({Key}) is unavailable in this host.", typeof(T).Name, key);
            return null;
        }
    }

    public async Task<PassengerSession?> OpenPassengerAsync(string repository, CancellationToken ct)
    {
        if (Passenger is not { } ide) { return null; }
        try { return await ide.Open(repository, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "Passenger IDE unavailable for {Repository}.", repository);
            return null;
        }
    }

    public async Task<CodebaseSymbolHit[]> PassengerSearchAsync(string? repository, string query, int limit, CancellationToken ct)
    {
        if (Passenger is not { } ide || string.IsNullOrWhiteSpace(query)) { return []; }
        try
        {
            if (!string.IsNullOrWhiteSpace(repository)) { _ = await ide.Open(repository, ct).ConfigureAwait(true); }
            var argsJson = BuildFindSymbolArgsJson(query.Trim(), Math.Clamp(limit, 1, 100));
            var res = await ide.RunTool("find_symbol", argsJson, ct).ConfigureAwait(true);
            return res.IsError ? [] : ParsePassengerSymbols(res.Text, limit);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "Passenger symbol search unavailable for '{Query}'.", query);
            return [];
        }
    }

    public async Task<Orchestration[]> OrchestrationsAsync(CancellationToken ct)
    {
        if (OrchestratorIndex is not { } index) { return []; }
        try { return await index.Active(includeRecentTerminal: true, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "IOrchestrator active list unavailable for the codebase session.");
            return [];
        }
    }

    public async Task<Orchestration?> OrchestrationInspectAsync(string orchestrationId, CancellationToken ct)
    {
        if (Orchestrator(orchestrationId) is not { } orch) { return null; }
        try { return await orch.Inspect(orchestrationId, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "IOrchestrator inspect unavailable for {OrchestrationId}.", orchestrationId);
            return null;
        }
    }

    public async Task<ConfirmationAnswer> ConfirmAsync(ConfirmationPlan plan, CancellationToken ct)
    {
        if (confirm is null) { return ConfirmationAnswer.Denied; }
        try { return await confirm(plan, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "Confirmation unavailable for plan {Plan}.", plan.Id);
            return ConfirmationAnswer.Denied;
        }
    }

    public Task<bool> FileExistsAsync(string path, CancellationToken ct) => worktreeFileExists is null ? Task.FromResult(false) : worktreeFileExists(path, ct);
    public Task<bool> DeleteFileAsync(string path, CancellationToken ct) => worktreeDelete is null ? Task.FromResult(false) : worktreeDelete(path, ct);

    public string? ReadWorktreeFile(string worktreePath, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(worktreePath) || string.IsNullOrWhiteSpace(relativePath)) { return null; }
        try
        {
            var full = PathConfinement.ResolveUnder(Path.GetFullPath(worktreePath), relativePath, refuseLinks: true);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            logger?.LogDebug(error, "Reading {Path} under {Worktree} failed.", relativePath, worktreePath);
            return null;
        }
    }

    internal static CodebaseSymbolHit[] ParsePassengerSymbols(string? rawText, int limit)
    {
        if (string.IsNullOrWhiteSpace(rawText)) { return []; }
        var start = rawText.IndexOf('[');
        var end = rawText.LastIndexOf(']');
        if (start < 0 || end <= start) { return []; }
        try
        {
            using var doc = JsonDocument.Parse(rawText[start..(end + 1)]);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) { return []; }
            var hits = new List<CodebaseSymbolHit>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (hits.Count >= limit || item.ValueKind != JsonValueKind.Object) { continue; }
                var name = ReadStr(item, "name");
                var path = ReadStr(item, "path");
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) { continue; }
                var kind = ReadStr(item, "kind") ?? "symbol";
                var container = ReadStr(item, "container");
                var line = item.TryGetProperty("line", out var l) && l.TryGetInt32(out var ln) ? ln : 1;
                hits.Add(new CodebaseSymbolHit(name, kind, path.Replace('\\', '/'), line, container, null));
            }
            return [.. hits];
        }
        catch (JsonException) { return []; }
    }

    private static string BuildFindSymbolArgsJson(string query, int limit)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("query", query);
            writer.WriteNumber("limit", limit);
            writer.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string? ReadStr(JsonElement obj, string prop)
        => obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;
}
