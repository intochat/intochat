using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Host;
using IntoChat.Host.Machine;
using IntoChat.Host.Orleans;
using IntoChat.Host.Strategies;
using IntoChat.Invocation;
using IntoChat.Modules.Devices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Execution;

internal static class HostAccessBridgeRegistration
{
    private static readonly ConditionalWeakTable<IServiceProvider, ConcurrentDictionary<NeuronId, HostAccessNeuron>> Cache = new();

#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IHostAccess>(
            "host.access",
            static (sp, id) => Cache.GetOrCreateValue(sp).GetOrAdd(
                id,
                key => new HostAccessNeuron(key, sp, sp.GetService<CallerAuthority>(), sp.GetService<IConfiguration>())));
    }
}

[Signal("host.access-changed")]
internal sealed record HostAccessChanged(string[] Roots) : Signal;

internal sealed record HostAccessState
{
    public string[] Roots { get; set; } = [];
}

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

    public Task<string[]> Roots() => Task.FromResult(State.Roots);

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
        await Save(State with { Roots = nextRoots }, [new HostAccessChanged(nextRoots)]).ConfigureAwait(true);
    }

    public async Task RevokeRoot(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = PathConfinement.Normalize(path);
        var remaining = State.Roots.Where(r => !PathComparer.Equals(r, full)).ToArray();
        if (remaining.Length == State.Roots.Length)
        {
            return;
        }

        await Save(State with { Roots = remaining }, [new HostAccessChanged(remaining)]).ConfigureAwait(true);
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
        => Task.FromResult(GetEffectiveRootsCore(conversationId, writeAccess));

    public Task<string> AuthorizePath(string? conversationId, string path, bool writeAccess)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var roots = GetEffectiveRootsCore(conversationId, writeAccess);
        var resolved = ResolveConfined(roots, path, configuration);
        if (writeAccess && !IsWritable(conversationId, resolved))
        {
            throw new ConfinementDenied(ConfinementReason.Outside);
        }

        if (!writeAccess)
        {
            ConsumeSingleUseLease(conversationId, resolved);
        }

        return Task.FromResult(resolved);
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
