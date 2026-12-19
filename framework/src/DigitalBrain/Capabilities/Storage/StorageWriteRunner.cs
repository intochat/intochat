using System.Globalization;
using DigitalBrain.Capabilities;
using DigitalBrain.Operations;

namespace DigitalBrain.Capabilities.Storage;

public delegate Task<CapabilityConnection<IStorage>> StorageOwner(ItemId item, CancellationToken ct);

public delegate Task<OperationResult> StorageWriteResult(IStorage storage, OperationId operation, CancellationToken ct);

public sealed class StorageWriteRunner(StorageOwner owner, StorageWriteResult result)
{
    private readonly StorageOwner _owner = owner ?? throw new ArgumentNullException(nameof(owner));
    private readonly StorageWriteResult _result = result ?? throw new ArgumentNullException(nameof(result));

    public async Task<OperationResult> Run(WritePlan plan, IOperation operation)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(operation);
        var ct = operation.Cancellation;
        try { return await ExecutePlanAsync(plan, operation, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return new OperationResult.Cancelled(); }
        catch (StorageException error) { return new OperationResult.Failed(error.Code, error.Message); }
    }

    private async Task<OperationResult> ExecutePlanAsync(WritePlan plan, IOperation operation, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var source = plan.Source is { } from ? await _owner(from, ct).ConfigureAwait(false) : null;
        var target = plan.TargetFolder is { } folder ? await _owner(folder, ct).ConfigureAwait(false) : null;
        if (plan.Kind is WriteKind.Move or WriteKind.Copy && source is not null && target is not null
            && !string.Equals(source.ConnectionKey, target.ConnectionKey, StringComparison.Ordinal))
        {
            return await new CrossConnectionMove(source, target, plan, operation, this).Run().ConfigureAwait(false);
        }
        var connection = source ?? target ?? throw new ArgumentException("The plan names neither a source nor a target folder.", nameof(plan));
        if (plan.DryRun) { return new OperationResult.Planned([Step(plan, connection.ConnectionKey)]); }
        var effective = await ApplyConflict(connection.Capability, plan, ct).ConfigureAwait(false);
        if (effective is null) { return new OperationResult.Failed("conflict", $"storage conflict: {plan.Name ?? plan.Source?.Value}"); }
        await operation.Report(0).ConfigureAwait(false);
        var done = await Write(connection.Capability, effective, ct).ConfigureAwait(false);
        if (done is OperationResult.Succeeded) { await operation.Report(1).ConfigureAwait(false); }
        return done;
    }

    public async Task<DigitalBrain.Confirmation.ConfirmationPlan> Confirmation(WritePlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var source = plan.Source is { } from ? await _owner(from, ct).ConfigureAwait(false) : null;
        var target = plan.TargetFolder is { } into ? await _owner(into, ct).ConfigureAwait(false) : null;
        var cross = source is not null && target is not null && !string.Equals(source.ConnectionKey, target.ConnectionKey, StringComparison.Ordinal);
        var name = plan.Kind is WriteKind.CreateFolder or WriteKind.WriteFile ? plan.Name! : await NameOf(source, plan.Source, ct).ConfigureAwait(false);
        var sourceFolder = await ParentNameOf(source, plan.Source, ct).ConfigureAwait(false);
        var folder = target is null ? sourceFolder : await NameOf(target, plan.TargetFolder, ct).ConfigureAwait(false);
        var storage = (plan.Kind == WriteKind.Delete ? source : target ?? source)?.Label ?? "this storage";
        return StorageConfirmation.For("cf-" + Guid.NewGuid().ToString("N"), plan, cross, name, storage, source?.Label ?? storage, folder, sourceFolder);
    }

    private static async Task<string> ParentNameOf(CapabilityConnection<IStorage>? connection, ItemId? item, CancellationToken ct)
    {
        if (connection is null || item is not { } id) { return string.Empty; }
        try
        {
            var ancestors = await connection.Capability.Ancestors(id, ct).ConfigureAwait(false);
            return ancestors.Count > 0 ? ancestors[^1].Name : string.Empty;
        }
        catch (StorageException) { return string.Empty; }
    }

    private static async Task<string> NameOf(CapabilityConnection<IStorage>? connection, ItemId? item, CancellationToken ct)
    {
        if (connection is null || item is not { } id) { return "this item"; }
        try
        {
            var name = (await connection.Capability.Stat(id, ct).ConfigureAwait(false)).Name;
            return string.IsNullOrWhiteSpace(name) ? connection.Label : name;
        }
        catch (StorageException)
        {
            return "this item";
        }
    }

    public static string FreeName(string name, IEnumerable<string> taken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(taken);
        var used = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
        if (!used.Contains(name)) { return name; }
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        for (var n = 1; ; n++)
        {
            var candidate = $"{stem} ({n.ToString(CultureInfo.InvariantCulture)}){extension}";
            if (!used.Contains(candidate)) { return candidate; }
        }
    }

    internal async Task<OperationResult> Write(IStorage storage, WritePlan plan, CancellationToken ct)
    {
        var id = await storage.Write(plan, ct).ConfigureAwait(false);
        return await _result(storage, id, ct).ConfigureAwait(false);
    }

    internal static async Task<List<Item>> Children(IStorage storage, ItemId folder, CancellationToken ct)
    {
        var all = new List<Item>();
        string? cursor = null;
        do
        {
            var page = await storage.List(folder, new ListQuery(cursor, ListQuery.MaxPageSize), ct).ConfigureAwait(false);
            all.AddRange(page.Items);
            cursor = page.NextCursor;
        }
        while (cursor is not null);
        return all;
    }

    private static async Task<WritePlan?> ApplyConflict(IStorage storage, WritePlan plan, CancellationToken ct)
    {
        if (await ResolveConflictTargetAsync(storage, plan, ct).ConfigureAwait(false) is not { } target) { return plan; }
        var taken = (await Children(storage, target.Folder, ct).ConfigureAwait(false)).Where(item => item.Id != target.Self).Select(item => item.Name).ToList();
        if (!taken.Contains(target.Name, StringComparer.OrdinalIgnoreCase)) { return plan; }
        return plan.Conflict switch
        {
            ConflictPolicy.Fail => null,
            ConflictPolicy.Rename when plan.Kind is WriteKind.Move or WriteKind.Copy => plan,
            ConflictPolicy.Rename => plan with { Name = FreeName(target.Name, taken), Conflict = ConflictPolicy.Fail },
            _ => plan,
        };
    }

    private static async Task<(ItemId Folder, string Name, ItemId? Self)?> ResolveConflictTargetAsync(IStorage storage, WritePlan plan, CancellationToken ct)
    {
        switch (plan.Kind)
        {
            case WriteKind.CreateFolder or WriteKind.WriteFile:
                return (plan.TargetFolder!.Value, plan.Name!, null);
            case WriteKind.Rename:
                var chain = await storage.Ancestors(plan.Source!.Value, ct).ConfigureAwait(false);
                return chain.Count == 0 ? null : (chain[^1].Id, plan.Name!, plan.Source);
            case WriteKind.Move or WriteKind.Copy:
                var name = (await storage.Stat(plan.Source!.Value, ct).ConfigureAwait(false)).Name;
                return (plan.TargetFolder!.Value, name, plan.Kind == WriteKind.Move ? plan.Source : null);
            default:
                return null;
        }
    }

    internal static string Step(WritePlan plan, string connection)
    {
        var kind = plan.Kind switch
        {
            WriteKind.CreateFolder => "create-folder",
            WriteKind.WriteFile => "write-file",
            _ => plan.Kind.ToString().ToLowerInvariant(),
        };
        return plan.Kind switch
        {
            WriteKind.CreateFolder or WriteKind.WriteFile => $"{kind} {connection}:{plan.TargetFolder?.Value}/{plan.Name}",
            WriteKind.Rename => $"{kind} {connection}:{plan.Source?.Value} -> {plan.Name}",
            WriteKind.Delete => $"{kind} {connection}:{plan.Source?.Value}{(plan.Permanent ? " permanent" : " to-trash")}",
            _ => $"{kind} {connection}:{plan.Source?.Value} -> {connection}:{plan.TargetFolder?.Value}",
        };
    }
}
