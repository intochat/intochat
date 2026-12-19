using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.Sdk;

namespace IntoChat.OS.Modules.Microsoft.Windows;

[GenerateSerializer, Alias("windows.folder-state")]
internal sealed record WindowsFolderState
{
    [Id(0)] public WindowsFolderGrant[] Grants { get; init; } = [];
}

[NeuronAlias("windows.folder-signals"), DefaultNeuronType(IWindowsFolderGateway.TypeName)]
internal interface IWindowsFolderSignals
{
    Task PublishFileChangedAsync(FileChanged change, CancellationToken cancellationToken = default);
}

[Neuron(IWindowsFolderGateway.TypeName)]
internal sealed class WindowsFolderNeuron(WindowsFolderWatcher? watcher = null)
    : Neuron<WindowsFolderState>, IWindowsFolderGateway, IWindowsFolderSignals
{
    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        watcher?.SyncBrain(Id.Brain.Value, State.Grants);
    }

    public async Task GrantSlotAsync(WindowsFolderGrant grant, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureAdministrativeCaller();
        ArgumentNullException.ThrowIfNull(grant);
        ArgumentException.ThrowIfNullOrWhiteSpace(grant.AppKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(grant.Slot);
        ArgumentException.ThrowIfNullOrWhiteSpace(grant.HostPath);

        var normalizedHostPath = DigitalBrain.Capabilities.Storage.Confinement.PathConfinement.Normalize(grant.HostPath);
        if (!Directory.Exists(normalizedHostPath)) { throw new DirectoryNotFoundException($"Host folder '{normalizedHostPath}' does not exist."); }

        var normalized = grant with { AppKey = grant.AppKey.Trim(), Slot = grant.Slot.Trim(), HostPath = normalizedHostPath };
        var updated = State.Grants.Where(e => !WindowsFolderPaths.MatchesGrant(e, normalized.AppKey, normalized.Slot)).Append(normalized).ToArray();
        var nextState = new WindowsFolderState { Grants = updated };
        await Store(nextState).ConfigureAwait(true);
        watcher?.SyncBrain(Id.Brain.Value, nextState.Grants);
    }

    public async Task RevokeAppAsync(string appKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureAdministrativeCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(appKey);
        var normalizedAppKey = appKey.Trim();
        var updated = State.Grants.Where(e => !string.Equals(e.AppKey, normalizedAppKey, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (updated.Length == State.Grants.Length) { return; }
        var nextState = new WindowsFolderState { Grants = updated };
        await Store(nextState).ConfigureAwait(true);
        watcher?.SyncBrain(Id.Brain.Value, nextState.Grants);
    }

    public Task<WindowsFolderGrant[]> ListGrantsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureAdministrativeCaller();
        return Task.FromResult(State.Grants);
    }

    public Task<FolderEntry[]> ListAsync(string slot, string relativePath = "", CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (normalizedRoot, targetDir) = WindowsFolderPaths.ResolveConfinedPath(State.Grants, Context.Caller, slot, relativePath, requireWrite: false, allowRoot: true);
        if (!Directory.Exists(targetDir)) { throw new DirectoryNotFoundException($"Directory '{relativePath}' was not found inside slot '{slot}'."); }
        var entries = new DirectoryInfo(targetDir).EnumerateFileSystemInfos()
            .Where(static e => !e.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(e => new FolderEntry(e.Name, Path.GetRelativePath(normalizedRoot, e.FullName).Replace('\\', '/'), e is DirectoryInfo, e is DirectoryInfo ? 0L : ((FileInfo)e).Length, e.LastWriteTimeUtc))
            .OrderByDescending(static e => e.IsDirectory)
            .ThenBy(static e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return Task.FromResult(entries);
    }

    public async Task<string> ReadTextAsync(string slot, string relativePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (_, fullPath) = WindowsFolderPaths.ResolveConfinedPath(State.Grants, Context.Caller, slot, relativePath, requireWrite: false, allowRoot: false);
        if (!File.Exists(fullPath)) { throw new FileNotFoundException($"File '{relativePath}' was not found inside slot '{slot}'.", fullPath); }
        return await File.ReadAllTextAsync(fullPath, cancellationToken).ConfigureAwait(true);
    }

    public async Task<byte[]> ReadBytesAsync(string slot, string relativePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (_, fullPath) = WindowsFolderPaths.ResolveConfinedPath(State.Grants, Context.Caller, slot, relativePath, requireWrite: false, allowRoot: false);
        if (!File.Exists(fullPath)) { throw new FileNotFoundException($"File '{relativePath}' was not found inside slot '{slot}'.", fullPath); }
        return await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(true);
    }

    public async Task WriteTextAsync(string slot, string relativePath, string content, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(content);
        var (_, fullPath) = WindowsFolderPaths.ResolveConfinedPath(State.Grants, Context.Caller, slot, relativePath, requireWrite: true, allowRoot: false);
        WindowsFolderPaths.EnsureParentDirectory(fullPath);
        await File.WriteAllTextAsync(fullPath, content, cancellationToken).ConfigureAwait(true);
    }

    public async Task WriteBytesAsync(string slot, string relativePath, byte[] content, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(content);
        var (_, fullPath) = WindowsFolderPaths.ResolveConfinedPath(State.Grants, Context.Caller, slot, relativePath, requireWrite: true, allowRoot: false);
        WindowsFolderPaths.EnsureParentDirectory(fullPath);
        await File.WriteAllBytesAsync(fullPath, content, cancellationToken).ConfigureAwait(true);
    }

    public Task<bool> ExistsAsync(string slot, string relativePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (_, fullPath) = WindowsFolderPaths.ResolveConfinedPath(State.Grants, Context.Caller, slot, relativePath, requireWrite: false, allowRoot: true);
        return Task.FromResult(File.Exists(fullPath) || Directory.Exists(fullPath));
    }

    public Task DeleteAsync(string slot, string relativePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (_, fullPath) = WindowsFolderPaths.ResolveConfinedPath(State.Grants, Context.Caller, slot, relativePath, requireWrite: true, allowRoot: false);
        if (File.Exists(fullPath)) { File.Delete(fullPath); return Task.CompletedTask; }
        if (Directory.Exists(fullPath)) { Directory.Delete(fullPath, recursive: true); return Task.CompletedTask; }
        throw new FileNotFoundException($"Entry '{relativePath}' was not found inside slot '{slot}'.", fullPath);
    }

    public Task MoveAsync(string slot, string sourceRelativePath, string destinationRelativePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (_, src) = WindowsFolderPaths.ResolveConfinedPath(State.Grants, Context.Caller, slot, sourceRelativePath, requireWrite: true, allowRoot: false);
        var (_, dst) = WindowsFolderPaths.ResolveConfinedPath(State.Grants, Context.Caller, slot, destinationRelativePath, requireWrite: true, allowRoot: false);
        if (File.Exists(src)) { WindowsFolderPaths.EnsureParentDirectory(dst); File.Move(src, dst, overwrite: true); return Task.CompletedTask; }
        if (Directory.Exists(src)) { WindowsFolderPaths.EnsureParentDirectory(dst); Directory.Move(src, dst); return Task.CompletedTask; }
        throw new FileNotFoundException($"Source '{sourceRelativePath}' was not found inside slot '{slot}'.", src);
    }

    public async Task PublishFileChangedAsync(FileChanged change, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureAdministrativeCaller();
        ArgumentNullException.ThrowIfNull(change);
        await Publish(change).ConfigureAwait(true);
    }

    private void EnsureAdministrativeCaller()
    {
        if (Context.Caller?.Actor is Actor.App) { throw new UnauthorizedAccessException("Apps are not permitted to administer Windows folder grants."); }
    }
}
