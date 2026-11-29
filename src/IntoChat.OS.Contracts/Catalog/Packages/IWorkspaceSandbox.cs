using IntoChat.OS.Modules.Apps.Flows;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps;

// Where workspace code runs, in the order a router asks: the owner's Paired PC, a local slot (unit host, sandbox worker,
// process or dev slot) and an Azure Container Apps job.
public enum WorkspaceSandboxKind
{
    PairedPc = 0,
    LocalSlot = 1,
    AcaJob = 2,
}

// One compiled orchestration script run once with an AppToken scoped to AllowedContracts.
public sealed record SandboxScript(
    DigitalBrain.BrainId Brain,
    AppPackage Package,
    byte[] AssemblyBytes,
    string Command,
    string? PayloadJson,
    IReadOnlyList<string> AllowedContracts);

// The one place workspace code runs: a scoped script, a build of a worktree, or a candidate booted and verified. Each
// adapter is one location and does what that location offers; for the rest it answers null, which means "not here", and
// the router asks the next location.
public interface IWorkspaceSandbox
{
    // Advertised by consented paired devices over their P-256 link and stored with their advertisement.
    const string CapabilityId = "ICodeSandbox";

    WorkspaceSandboxKind Kind { get; }

    Task<SandboxDispatchResult?> Run(SandboxScript script, CancellationToken ct)
        => Task.FromResult<SandboxDispatchResult?>(null);

    Task<EngineerBuildReport?> Build(string worktreePath, IReadOnlyList<string> changedFiles, CancellationToken ct)
        => Task.FromResult<EngineerBuildReport?>(null);

    // The candidate runtime this location boots candidates on, or null when it boots none.
    string? CandidateHost => null;

    Task<EngineerLiveReport?> Verify(CandidateLiveVerificationRequest request, CancellationToken ct)
        => Task.FromResult<EngineerLiveReport?>(null);
}

// Asks the registered adapters in location order (PairedPc, LocalSlot, AcaJob) and returns the first answer. Within one
// location the last registered answers first, as one registration replaces another; a built-in adapter registers at the
// front (AddBuiltInWorkspaceSandbox), so a host's or a fact's own adapter answers before it however they were ordered.
public sealed class WorkspaceSandboxRouter(IEnumerable<IWorkspaceSandbox> sandboxes)
{
    public IReadOnlyList<IWorkspaceSandbox> Adapters { get; } = [.. sandboxes.Select(static (s, i) => (s, i)).OrderBy(static p => p.s.Kind).ThenByDescending(static p => p.i).Select(static p => p.s)];

    public string? CandidateHost => Adapters.Select(static a => a.CandidateHost).FirstOrDefault(static h => h is not null);

    public async Task<SandboxDispatchResult> Run(SandboxScript script, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(script);
        foreach (var adapter in Adapters)
        {
            if (await adapter.Run(script, ct).ConfigureAwait(false) is { } result) { return result; }
        }

        throw new InvalidOperationException("No workspace sandbox runs scripts in this installation.");
    }

    public async Task<EngineerLiveReport> Verify(CandidateLiveVerificationRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var host = Adapters.FirstOrDefault(static a => a.CandidateHost is not null)
            ?? throw new InvalidOperationException("No workspace sandbox boots candidates in this installation.");
        return await host.Verify(request, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"{host.CandidateHost} did not verify the candidate.");
    }
}

public static class WorkspaceSandboxServices
{
    public static IServiceCollection AddBuiltInWorkspaceSandbox<T>(this IServiceCollection services)
        where T : class, IWorkspaceSandbox
    {
        ArgumentNullException.ThrowIfNull(services);
        if (!services.Any(static d => d.ServiceType == typeof(IWorkspaceSandbox) && d.ImplementationType == typeof(T)))
        {
            services.Insert(0, ServiceDescriptor.Singleton<IWorkspaceSandbox, T>());
        }

        return services.AddWorkspaceSandboxRouter();
    }

    public static IServiceCollection AddBuiltInWorkspaceSandbox<T>(this IServiceCollection services, Func<IServiceProvider, T> factory)
        where T : class, IWorkspaceSandbox
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(factory);
        if (!services.Any(static d => d.ServiceType == typeof(IWorkspaceSandbox) && d.ImplementationFactory?.Method.ReturnType == typeof(T)))
        {
            services.Insert(0, ServiceDescriptor.Singleton<IWorkspaceSandbox, T>(factory));
        }

        return services.AddWorkspaceSandboxRouter();
    }

    public static IServiceCollection AddWorkspaceSandboxRouter(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (!services.Any(static d => d.ServiceType == typeof(WorkspaceSandboxRouter)))
        {
            services.AddSingleton<WorkspaceSandboxRouter>();
        }

        return services;
    }
}
