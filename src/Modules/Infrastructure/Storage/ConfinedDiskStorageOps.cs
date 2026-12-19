using System.Security.Cryptography;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Operations;
using IntoChat.OS.Host.Primitives;

namespace IntoChat.OS.Modules.LocalDisk;

internal sealed partial class ConfinedDiskStorage
{
    public async Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ct.ThrowIfCancellationRequested();
        var host = _operations ?? throw new InvalidOperationException("Confined disk writes need the host's operations.");
        var sha = plan.Inline is { } bytes ? Convert.ToHexStringLower(SHA256.HashData(bytes.Span)) : null;
        var operation = await host.Start(new ConfinedDiskOperation(plan with { Inline = null }, plan.Inline?.Length, sha), ct).ConfigureAwait(false);
        _ = Task.Run(() => CompleteWrite(plan, operation, ct), CancellationToken.None);
        return operation.Id;
    }

    public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ct.ThrowIfCancellationRequested();
        if (plan.Kind != WriteKind.WriteFile || plan.DryRun) { throw new Unsupported(plan.TargetFolder); }
        var roots = CurrentRoots();
        return Task.FromResult(Guard(plan.TargetFolder, () =>
        {
            var destination = Prepare(roots, plan).Destination ?? throw new Unsupported(plan.TargetFolder);
            destination = Place(destination, plan.Conflict, source: null, plan.TargetFolder);
            var stage = Partial(destination);
            Recheck(roots, destination, plan.TargetFolder);
            PathConfinement.RequireNoLinks(Path.GetDirectoryName(destination)!);
            var stream = new FileStream(stage, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 64 * 1024, FileOptions.Asynchronous);
            return (StorageWriteStream)new WriteHandle(this, plan, stage, new BoundedWriteStream(stream, MaxWriteBytes, plan.TargetFolder));
        }));
    }

    private async Task CompleteWrite(WritePlan plan, IOperation operation, CancellationToken requested)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(requested, operation.Cancellation);
        var ct = cancellation.Token;
        OperationResult result;
        try
        {
            ct.ThrowIfCancellationRequested();
            _ = Prepare(CurrentRoots(), plan);
            result = await ExecuteWritePlanAsync(plan, operation, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { result = new OperationResult.Cancelled(); }
        catch (StorageException error) { result = new OperationResult.Failed(error.Code, error.Message); }
        catch (UnauthorizedAccessException) { result = new OperationResult.Failed("denied", "Storage access was denied."); }
        catch (IOException error) { result = new OperationResult.Failed(IoCode(error), "The storage change could not be completed."); }
        catch (ArgumentException) { result = new OperationResult.Failed("invalid-plan", "The storage plan is invalid."); }
        await operation.Complete(result).ConfigureAwait(false);
    }

    private async Task<OperationResult> ExecuteWritePlanAsync(WritePlan plan, IOperation operation, CancellationToken ct)
    {
        if (plan.DryRun) { return new OperationResult.Planned([plan.Kind.ToString()]); }
        await operation.Report(0).ConfigureAwait(false);
        await Apply(plan, ct).ConfigureAwait(false);
        await operation.Report(1).ConfigureAwait(false);
        return new OperationResult.Succeeded();
    }

    private async Task Apply(WritePlan plan, CancellationToken ct)
    {
        if (plan.Kind == WriteKind.WriteFile) { await ApplyInlineWriteFileAsync(plan, ct).ConfigureAwait(false); return; }
        using var held = await Hold(CurrentRoots(), [plan.Source, plan.TargetFolder], ct).ConfigureAwait(false);
        var roots = CurrentRoots();
        var (source, destination) = Prepare(roots, plan);
        ct.ThrowIfCancellationRequested();
        ApplyMutatingPlan(roots, plan, source, destination);
    }

    private async Task ApplyInlineWriteFileAsync(WritePlan plan, CancellationToken ct)
    {
        if (plan.Inline is not { } content) { throw new Unsupported(plan.TargetFolder); }
        if (content.Length > MaxWriteBytes) { throw new QuotaExceeded(plan.TargetFolder); }
        RequireRoom(CurrentRoots(), content.Length, replaced: 0, plan.TargetFolder);
        await using var writer = await OpenWrite(plan, ct).ConfigureAwait(false);
        await writer.Content.WriteAsync(content, ct).ConfigureAwait(false);
        _ = await writer.Commit(ct).ConfigureAwait(false);
    }

    private async Task<ItemId> Commit(string stage, WritePlan plan, CancellationToken ct)
    {
        using var held = await Hold(CurrentRoots(), [plan.TargetFolder], ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var roots = CurrentRoots();
        var baseDestination = Prepare(roots, plan).Destination ?? throw new Unsupported(plan.TargetFolder);
        var destination = Place(baseDestination, plan.Conflict, source: null, plan.TargetFolder);
        Recheck(roots, destination, plan.TargetFolder);
        var overwrite = plan.Conflict == ConflictPolicy.Overwrite;
        if ((!overwrite && Exists(destination)) || Directory.Exists(destination)) { throw new Conflict(plan.TargetFolder); }
        RequireRoom(roots, new FileInfo(stage).Length, File.Exists(destination) ? new FileInfo(destination).Length : 0, plan.TargetFolder);
        _ = Guard(plan.TargetFolder, () => { File.Move(stage, destination, overwrite); return true; });
        return EncodeItemId(RootContaining(roots, destination), destination);
    }

    private async Task<Held> Hold(IReadOnlyList<LocalRoot> roots, ItemId?[] items, CancellationToken ct)
    {
        var folders = items.OfType<ItemId>()
            .Select(item => ResolveItemId(item, roots).Root.Path)
            .Distinct(PathComparer)
            .Order(StringComparer.Ordinal)
            .ToArray();
        var taken = new List<SemaphoreSlim>(folders.Length);
        try
        {
            foreach (var folder in folders)
            {
                var gate = _coordinator?.GateFor(folder) ?? _ownGate;
                await gate.WaitAsync(ct).ConfigureAwait(false);
                taken.Add(gate);
            }
        }
        catch { foreach (var gate in taken) { _ = gate.Release(); } throw; }
        return new Held(taken);
    }

    private sealed partial class Held(List<SemaphoreSlim> gates) : IDisposable
    {
        public void Dispose() { foreach (var gate in gates) { _ = gate.Release(); } }
    }
}
