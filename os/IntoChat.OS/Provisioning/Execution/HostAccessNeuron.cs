using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Host;
using IntoChat.Host.Machine;
using IntoChat.Host.Orleans;
using IntoChat.Host.Strategies;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Devices;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
using IntoChat.Neurons;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Host.Execution;

[Signal("host.access-changed")]
internal sealed record HostAccessChanged(string[] Roots, LocalAccessScope Scope = LocalAccessScope.FullLocal) : Signal;

internal sealed record HostAccessState
{
    public string[] Roots { get; set; } = [];
    public bool DownloadsAutoSeeded { get; set; }
    public LocalAccessScope Scope { get; set; } = LocalAccessScope.FullLocal;
}

[Neuron("host.access")]
internal sealed class HostAccessNeuron(
    NeuronId id,
    IServiceProvider services,
    CallerAuthority? edge = null,
    IConfiguration? configuration = null)
    : OsStateServiceBase<HostAccessState>(id, services, "host.access"), IHostAccess
{
    private readonly Dictionary<string, List<RootLease>> _leases = new(StringComparer.Ordinal);

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public Task<LocalAccessScope> Scope() => Task.FromResult(State.Scope);

    public async Task SetScope(LocalAccessScope scope)
    {
        if (State.Scope == scope)
        {
            return;
        }

        if (scope == LocalAccessScope.SelectedFolders)
        {
            await EnsureDefaultDownloadsSeededAsync().ConfigureAwait(true);
        }

        var next = State with { Scope = scope };
        var effectiveRoots = scope == LocalAccessScope.FullLocal ? EnumerateReadyDriveRoots() : next.Roots;
        await Save(next, [new HostAccessChanged(effectiveRoots, scope)]).ConfigureAwait(true);
    }

    public async Task<string[]> Roots()
    {
        if (State.Scope == LocalAccessScope.FullLocal)
        {
            return EnumerateReadyDriveRoots();
        }

        await EnsureDefaultDownloadsSeededAsync().ConfigureAwait(true);
        return State.Roots;
    }

    public async Task AllowRoot(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = PathConfinement.Normalize(path);
        if (!System.IO.Directory.Exists(full))
        {
            throw new DirectoryNotFoundException($"'{full}' is not a folder on this machine.");
        }

        if (State.Roots.Contains(full, PathComparer))
        {
            return;
        }

        var nextRoots = (string[])[.. State.Roots, full];
        await Save(State with { Roots = nextRoots, DownloadsAutoSeeded = true }, [new HostAccessChanged(nextRoots)]).ConfigureAwait(true);
    }

    public async Task RevokeRoot(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = PathConfinement.Normalize(path);
        var remaining = State.Roots.Where(r => !PathComparer.Equals(r, full)).ToArray();
        if (remaining.Length == State.Roots.Length)
        {
            if (!State.DownloadsAutoSeeded)
            {
                await Save(State with { DownloadsAutoSeeded = true }, []).ConfigureAwait(true);
            }
            return;
        }

        await Save(State with { Roots = remaining, DownloadsAutoSeeded = true }, [new HostAccessChanged(remaining)]).ConfigureAwait(true);
    }

    public Task GrantSessionLease(string conversationId, string path, bool singleUseReadOnly)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var caller = edge?.Current;
        if (edge is not null && (caller is null || caller.Actor is Actor.Agent || (caller.Actor is Actor.Person && !caller.IsOwnerPresent)))
        {
            throw new UnauthorizedAccessException("Only an in-person owner, module, or kernel caller may grant session root leases.");
        }

        var normalized = ResolveConfined([PathConfinement.Normalize(path)], path, configuration);
        var root = File.Exists(normalized) ? Path.GetDirectoryName(normalized) ?? normalized : normalized;
        var key = conversationId.Trim();
        if (!_leases.TryGetValue(key, out var list))
        {
            list = [];
            _leases[key] = list;
        }

        _ = list.RemoveAll(e => PathComparer.Equals(e.RootPath, root) && e.SingleUse == singleUseReadOnly);
        list.Add(new RootLease(root, singleUseReadOnly, singleUseReadOnly));
        return Task.CompletedTask;
    }

    public Task RevokeSessionLeases(string conversationId)
    {
        if (!string.IsNullOrWhiteSpace(conversationId))
        {
            _ = _leases.Remove(conversationId.Trim());
        }

        return Task.CompletedTask;
    }

    public Task<string[]> EffectiveRoots(string? conversationId, bool writeAccess = false)
        => Task.FromResult(State.Scope == LocalAccessScope.FullLocal
            ? EnumerateReadyDriveRoots()
            : GetEffectiveRootsCore(conversationId, writeAccess));

    public async Task<string> AuthorizePath(string? conversationId, string path, bool writeAccess)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string[] roots;
        if (State.Scope == LocalAccessScope.FullLocal)
        {
            roots = EnumerateReadyDriveRoots();
        }
        else
        {
            await EnsureDefaultDownloadsSeededAsync().ConfigureAwait(true);
            roots = GetEffectiveRootsCore(conversationId, writeAccess);
        }

        var resolved = ResolveConfined(roots, path, configuration);
        if (writeAccess && State.Scope != LocalAccessScope.FullLocal && !IsWritable(conversationId, resolved))
        {
            throw new ConfinementDenied(ConfinementReason.Outside);
        }

        if (!writeAccess && State.Scope != LocalAccessScope.FullLocal)
        {
            ConsumeSingleUseLease(conversationId, resolved);
        }

        return resolved;
    }

    internal static string[] EnumerateReadyDriveRoots()
    {
        try
        {
            return DriveInfo.GetDrives()
                .Where(static d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Network)
                .Select(static d => PathConfinement.Normalize(d.RootDirectory.FullName))
                .Where(static root => !IsInternalMacSystemVolume(root))
                .Distinct(PathComparer)
                .OrderBy(static p => p, PathComparer)
                .ToArray();
        }
        catch (IOException)
        {
            return [];
        }
    }

    private static bool IsInternalMacSystemVolume(string root)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        return root.StartsWith("/System/Volumes/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(root, "/dev", StringComparison.OrdinalIgnoreCase)
            || string.Equals(root, "/net", StringComparison.OrdinalIgnoreCase)
            || string.Equals(root, "/home", StringComparison.OrdinalIgnoreCase)
            || string.Equals(root, "/private/var/vm", StringComparison.OrdinalIgnoreCase);
    }

    private async Task EnsureDefaultDownloadsSeededAsync()
    {
        if (State.DownloadsAutoSeeded || State.Roots.Length > 0)
        {
            return;
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var downloads = string.IsNullOrWhiteSpace(userProfile) ? null : Path.Combine(userProfile, "Downloads");
        string[] nextRoots = downloads is { Length: > 0 } && System.IO.Directory.Exists(downloads)
            ? [PathConfinement.Normalize(downloads)]
            : [];
        await Save(State with { Roots = nextRoots, DownloadsAutoSeeded = true }, []).ConfigureAwait(true);
    }

    internal static string ResolveConfined(IReadOnlyList<string> roots, string path, IConfiguration? configuration)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var defaultHome = Path.Combine(userProfile, ".intochat");
        var legacyHome = Path.Combine(userProfile, ".digitalbrain");
        var osStateDir = Path.Combine(defaultHome, "state");
        var secretsDir = Path.Combine(defaultHome, "secrets");
        var resolved = PathConfinement.Resolve(roots, path, PathConfinement.Current, osStateDir, secretsDir);
        string[] extraDenied = [defaultHome, secretsDir, legacyHome, Path.Combine(legacyHome, "secrets")];
        if (configuration is not null && SovereignHome.Resolve(configuration) is { IsInMemory: false, RootPath.Length: > 0 } home)
        {
            extraDenied = [.. extraDenied, home.RootPath, Path.Combine(home.RootPath, "secrets")];
        }

        foreach (var denied in extraDenied)
        {
            if (!string.IsNullOrWhiteSpace(denied) && PathConfinement.IsInside(resolved, PathConfinement.Normalize(denied), PathConfinement.Current))
            {
                throw new ConfinementDenied(ConfinementReason.HardDeny);
            }
        }

        return resolved;
    }

    private string[] GetEffectiveRootsCore(string? conversationId, bool writeAccess)
    {
        var leased = !string.IsNullOrWhiteSpace(conversationId) && _leases.TryGetValue(conversationId.Trim(), out var list)
            ? list.Where(e => !writeAccess || !e.ReadOnly).Select(static e => e.RootPath)
            : [];
        return [.. State.Roots.Concat(leased).Where(static r => !string.IsNullOrWhiteSpace(r)).Distinct(PathComparer)];
    }

    private bool IsWritable(string? conversationId, string resolved)
    {
        if (State.Roots.Any(r => PathConfinement.IsInside(resolved, r, PathConfinement.Current)))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(conversationId)
            && _leases.TryGetValue(conversationId.Trim(), out var list)
            && list.Any(e => !e.ReadOnly && PathConfinement.IsInside(resolved, e.RootPath, PathConfinement.Current));
    }

    private void ConsumeSingleUseLease(string? conversationId, string resolved)
    {
        if (string.IsNullOrWhiteSpace(conversationId) || !_leases.TryGetValue(conversationId.Trim(), out var list))
        {
            return;
        }

        var idx = list.FindIndex(e => e.SingleUse && PathConfinement.IsInside(resolved, e.RootPath, PathConfinement.Current));
        if (idx >= 0)
        {
            list.RemoveAt(idx);
            if (list.Count == 0)
            {
                _ = _leases.Remove(conversationId.Trim());
            }
        }
    }

    private sealed record RootLease(string RootPath, bool ReadOnly, bool SingleUse);
}

internal sealed class HostAccessRootProvider(IServiceProvider services, MachineId thisMachine) : IConsentedFolderRootProvider
{
    public async Task<string[]> GetConsentedRootsAsync(string brainId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(brainId))
        {
            return [];
        }

        var edge = services.GetService<CallerAuthority>();
        var brain = new BrainId(brainId);
        using var scope = edge?.Enter(edge.Module("provisioning", brain));
        var key = $"{brainId}:{thisMachine.Value}";
        var access = SiloNeurons.Get<IHostAccess>(services, new NeuronId(brain, "host.access", key));
        return await access.Roots().ConfigureAwait(false);
    }
}

internal sealed class HostAccessFolderLeaseBroker(IServiceProvider services, MachineId thisMachine) : ILocalFolderLeaseBroker
{
    private IHostAccess Resolve(BrainId brain)
        => SiloNeurons.Get<IHostAccess>(services, new NeuronId(brain, "host.access", $"{brain.Value}:{thisMachine.Value}"));

    public async Task<LocalAccessScope> GetScopeAsync(BrainId brain, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var edge = services.GetService<CallerAuthority>();
        using var scope = edge?.Enter(edge.Module("provisioning", brain));
        return await Resolve(brain).Scope().ConfigureAwait(false);
    }

    public async Task SetScopeAsync(BrainId brain, LocalAccessScope scopeValue, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var edge = services.GetService<CallerAuthority>();
        using var scope = edge?.Enter(edge.Module("provisioning", brain));
        await Resolve(brain).SetScope(scopeValue).ConfigureAwait(false);
    }

    public async Task<string[]> ListRootsAsync(BrainId brain, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var edge = services.GetService<CallerAuthority>();
        using var scope = edge?.Enter(edge.Module("provisioning", brain));
        return await Resolve(brain).Roots().ConfigureAwait(false);
    }

    public async Task AllowRootAsync(BrainId brain, string folderPath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var edge = services.GetService<CallerAuthority>();
        using var scope = edge?.Enter(edge.Module("provisioning", brain));
        await Resolve(brain).AllowRoot(folderPath).ConfigureAwait(false);
    }

    public async Task RevokeRootAsync(BrainId brain, string folderPath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var edge = services.GetService<CallerAuthority>();
        using var scope = edge?.Enter(edge.Module("provisioning", brain));
        await Resolve(brain).RevokeRoot(folderPath).ConfigureAwait(false);
    }

    public async Task GrantSessionLeaseAsync(BrainId brain, string conversationId, string path, bool readOnly = false, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var edge = services.GetService<CallerAuthority>();
        using var scope = edge?.Enter(edge.Module("provisioning", brain));
        await Resolve(brain).GrantSessionLease(conversationId, path, readOnly).ConfigureAwait(false);
    }

    public async Task<string> AuthorizePathAsync(BrainId brain, string? conversationId, string path, bool writeAccess, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var edge = services.GetService<CallerAuthority>();
        using var scope = edge?.Enter(edge.Module("provisioning", brain));
        return await Resolve(brain).AuthorizePath(conversationId, path, writeAccess).ConfigureAwait(false);
    }
}
