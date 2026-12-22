using DigitalBrain;
using IntoChat.OS.Access;
using IntoChat.OS.Capabilities;
using IntoChat.OS.Host.Http.Surface;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Logging;
using Idn = IntoChat.OS.Capabilities.Identity;

namespace IntoChat.OS.Modules.Apps.Scripts;

internal sealed partial class BehaviorGrantCoordinator(IServiceProvider? services, ILogger logger)
{
    public static void RequireMountAuthority(Caller? caller)
    {
        if (caller is not null && caller.Actor is not (Actor.Person or Actor.Kernel))
        {
            throw new UnauthorizedAccessException(
                $"Mounting or unmounting behavior scripts requires a Person or Kernel caller (received {caller.Actor.GetType().Name}).");
        }
    }

    public static Caller? CaptureScriptCaller(
        BrainId brainId, Caller? caller, EdgeAuthority? edge, string scriptId, string? ownerPrincipalId, string? ownerAccountId)
    {
        if (edge is null) { return null; }
        var appId = $"script.{scriptId}";
        var person = caller?.For
            ?? (!string.IsNullOrWhiteSpace(ownerPrincipalId) && !string.IsNullOrWhiteSpace(ownerAccountId)
                ? new Actor.Person(ownerPrincipalId, ownerAccountId)
                : new Actor.Person(AppPrincipal.Id(appId), brainId.Value));
        return edge.App(appId, person, brainId);
    }

    public async Task EnsureGrantsAsync(
        BrainId brain, Caller? caller, string scriptId, string[] scopedContracts,
        string? ownerPrincipalId, string? ownerAccountId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var identityClient = Resolve<IIdentityClient>();
        if (identityClient is null) { return; }
        var assemblies = Resolve<IContractAssemblySource>()?.ContractAssemblies();
        var effectiveContracts = ExpandCompanionContracts(scopedContracts, assemblies);
        var grantee = $"app:script.{scriptId}";
        if (Resolve<EdgeAuthority>() is null)
        {
            if (caller?.Actor is Actor.Person) { await GrantMissingTargetsAsync(identityClient, brain.Value, grantee, effectiveContracts).ConfigureAwait(false); }
            return;
        }
        try
        {
            await RunCleanEdgeAsync(async () =>
            {
                var ownerCaller = await ResolveDirectOwnerCallerAsync(identityClient, brain, caller, ownerPrincipalId, ownerAccountId, ct).ConfigureAwait(false);
                if (ownerCaller is null) { return; }
                await GrantMissingTargetsAsync(identityClient, Resolve<EdgeAuthority>(), ownerCaller, brain.Value, grantee, effectiveContracts).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException ex) { LogGrantSkipped(logger, ex, scriptId, brain.Value); }
    }

    public async Task RevokeGrantsAsync(BrainId brain, Caller? caller, string scriptId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var identityClient = Resolve<IIdentityClient>();
        if (identityClient is null) { return; }
        var appId = $"script.{scriptId}";
        var grantee = $"app:{appId}";
        if (Resolve<EdgeAuthority>() is null)
        {
            if (caller?.Actor is not Actor.Person) { return; }
            var directActive = await identityClient.ListGrants(brain.Value).ConfigureAwait(false);
            foreach (var grant in directActive.Where(g => string.Equals(g.Grantee, grantee, StringComparison.Ordinal) || string.Equals(g.AppId, appId, StringComparison.Ordinal)))
            {
                await identityClient.RevokeAsOwner(brain.Value, grant.Id).ConfigureAwait(false);
            }
            return;
        }
        try
        {
            await RunCleanEdgeAsync(async () =>
            {
                var edge = Resolve<EdgeAuthority>();
                var ownerCaller = await ResolveDirectOwnerCallerAsync(identityClient, brain, caller, null, null, ct).ConfigureAwait(false);
                if (edge is null || ownerCaller is null) { return; }
                var active = await identityClient.ListGrants(brain.Value).ConfigureAwait(false);
                foreach (var grant in active.Where(g => string.Equals(g.Grantee, grantee, StringComparison.Ordinal) || string.Equals(g.AppId, appId, StringComparison.Ordinal)))
                {
                    using (edge.Enter(ownerCaller))
                    {
                        await identityClient.RevokeAsOwner(brain.Value, grant.Id).ConfigureAwait(false);
                    }
                }
            }).ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException ex) { LogRevokeSkipped(logger, ex, scriptId, brain.Value); }
    }

    private async Task<Caller?> ResolveDirectOwnerCallerAsync(
        IIdentityClient identityClient, BrainId brain, Caller? caller, string? ownerPrincipalId, string? ownerAccountId, CancellationToken ct)
    {
        var edge = Resolve<EdgeAuthority>();
        if (edge is null) { return null; }
        if (caller is { Actor: Actor.Person p } && !AppPrincipal.IsApp(p.Principal))
        {
            return edge.Person(p.Principal, p.Account, brain);
        }
        var stamp = await BrainOwners.ResolveOrFallbackStampAsync(identityClient, brain, ct).ConfigureAwait(false);
        var account = !string.IsNullOrWhiteSpace(ownerAccountId) ? ownerAccountId! : stamp.AccountId;
        var principal = !string.IsNullOrWhiteSpace(ownerPrincipalId) ? ownerPrincipalId! : stamp.PrincipalId;
        return edge.Person(principal, account, brain);
    }

    private static async Task GrantMissingTargetsAsync(
        IIdentityClient identityClient, string brainId, string grantee, string[] effectiveContracts)
        => await GrantMissingTargetsAsync(identityClient, null, null, brainId, grantee, effectiveContracts).ConfigureAwait(false);

    private static async Task GrantMissingTargetsAsync(
        IIdentityClient identityClient, EdgeAuthority? edge, Caller? ownerCaller, string brainId, string grantee, string[] effectiveContracts)
    {
        var existing = await identityClient.ListGrants(brainId).ConfigureAwait(false);
        var granted = new HashSet<string>(
            existing.Where(g => !g.Revoked && string.Equals(g.Grantee, grantee, StringComparison.Ordinal)
                && string.Equals(g.Scope, Idn.GrantRelations.Run, StringComparison.Ordinal)).Select(static g => g.Target),
            StringComparer.Ordinal);
        foreach (var contract in effectiveContracts)
        {
            var target = $"{contract}/{brainId}/*";
            if (granted.Add(target))
            {
                using (edge is not null && ownerCaller is not null ? edge.Enter(ownerCaller) : null)
                {
                    await identityClient.GrantAsOwner(brainId, Idn.Grant.Tuple($"brain:{brainId}", grantee, target, Idn.GrantRelations.Run)).ConfigureAwait(false);
                }
            }
        }
        var cursorTarget = $"{IScriptCursor.SubscriberType}/{brainId}/*";
        if (granted.Add(cursorTarget))
        {
            using (edge is not null && ownerCaller is not null ? edge.Enter(ownerCaller) : null)
            {
                await identityClient.GrantAsOwner(brainId, Idn.Grant.Tuple($"brain:{brainId}", grantee, cursorTarget, Idn.GrantRelations.Run)).ConfigureAwait(false);
            }
        }
    }

    private static string[] ExpandCompanionContracts(IReadOnlyList<string> scopedContracts, IEnumerable<System.Reflection.Assembly>? assemblies = null)
    {
        var expanded = new HashSet<string>(scopedContracts, StringComparer.Ordinal);
        foreach (var d in NeuronContractDiscovery.Discover(assemblies: assemblies, filterAliases: [.. scopedContracts]))
        {
            if (!string.IsNullOrWhiteSpace(d.DefaultNeuronType)) { expanded.Add(d.DefaultNeuronType); }
            if (!string.IsNullOrWhiteSpace(d.Alias)) { expanded.Add(d.Alias); }
            foreach (var alias in d.AllAliases) { if (!string.IsNullOrWhiteSpace(alias)) { expanded.Add(alias); } }
        }
        AddCompanionSets(expanded);
        return [.. expanded];
    }

    private static void AddCompanionSets(HashSet<string> expanded)
    {
        if (expanded.Contains("github.issue") || expanded.Contains("github.pull-request") || expanded.Contains("github.repository"))
        { expanded.UnionWith(["github.repository-index", "github", "policies"]); }
        if (expanded.Contains("linear.issue") || expanded.Contains("linear.team") || expanded.Contains("linear.project"))
        { expanded.UnionWith(["linear.issue", "linear.team", "linear.project", "connections.catalog"]); }
        if (expanded.Contains("devbox.roslyn") || expanded.Contains("devbox.aspire")) { expanded.Add("devbox"); }
        if (expanded.Contains("conversation")) { expanded.Add("threads"); }
        if (expanded.Contains("ai.memory")) { expanded.Add("knowledge.store"); }
        if (expanded.Contains("ai.runtime")) { expanded.UnionWith(["ai.turn", "ai.ask", "ai.llm", "ai.memory", "ai.resonance"]); }
        if (expanded.Contains("ai.orchestration")) { expanded.Add("ai.orchestrator"); }
    }

    private static Task RunCleanEdgeAsync(Func<Task> work)
    {
        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(work);
        }
    }

    private TService? Resolve<TService>() where TService : class => services?.GetService(typeof(TService)) as TService;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping grant provisioning for behavior '{ScriptId}' in brain '{Brain}'.")]
    private static partial void LogGrantSkipped(ILogger logger, Exception error, string scriptId, string brain);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipping grant revocation for behavior '{ScriptId}' in brain '{Brain}'.")]
    private static partial void LogRevokeSkipped(ILogger logger, Exception error, string scriptId, string brain);
}
