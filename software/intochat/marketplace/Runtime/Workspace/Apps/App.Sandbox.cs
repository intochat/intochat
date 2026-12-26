using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities;
using IntoChat.Host.Configuration;
using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Sandbox.Signals;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host.Protocol;
using IntoChat.Sdk.UI.Host.Protocol.Shared;
using IntoChat.Sdk.UI.Protocol;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

internal sealed partial class App
{
    internal static AppPackage? TryExtractPackage(string name, AppState state, ILogger? log = null)
        => AppPackageExtensions.TryFromFiles(
            name, state.Version, state.Files, state.Manifest?.Title,
            state.Manifest?.Description, state.Publisher ?? state.Origin?.Publisher, log);

    private async Task DeployPackageAsync(AppPackage package, CancellationToken cancellationToken)
    {
        var compiler = ports?.ScriptCompiler;
        var bridge = ports?.SandboxBridge;
        if (compiler is null || bridge is null) { return; }
        var name = Name();
        var compiled = await compiler.CompilePackageAsync(package, cancellationToken).ConfigureAwait(true);
        if (!compiled.Succeeded)
        {
            throw new InvalidOperationException($"Failed to compile app '{name}': {string.Join("; ", compiled.Errors)}");
        }
        var compiledPackage = compiled.EnrichedPackage ?? package;
        await EnsureAppViewGrantAsync(cancellationToken).ConfigureAwait(true);
        var settingsJson = JsonSerializer.Serialize(State.Settings, WorkspaceJsonContext.Default.DictionaryStringString);
        var deployment = await bridge.DeployPackageAsync(
            BrainId(), compiledPackage, compiled.AssemblyBytes, null, settingsJson, cancellationToken).ConfigureAwait(true);
        if (!deployment.Succeeded)
        {
            throw new InvalidOperationException(deployment.Error ?? $"Sandbox failed to deploy '{name}'.");
        }
        var appRefKey = IntoChat.Sdk.Sandbox.Primitives.AppRef.Of(new BrainId(BrainId()), name).Key;
        AppSignalDispatchBarrier.RegisterDeployedSignals(
            appRefKey,
            [
                .. compiledPackage.Needs.Signals,
                .. compiledPackage.Needs.Commands.Select(static c => c.Name),
                .. deployment.DiscoveredSignals,
                .. deployment.DiscoveredCommands,
            ]);
    }

    private async Task EnsureAppViewGrantAsync(CancellationToken cancellationToken)
    {
        if (ports?.IdentityClient is not { } identityClient) { return; }
        var brain = BrainId();
        var name = Name();
        if (string.IsNullOrWhiteSpace(brain) || string.IsNullOrWhiteSpace(name)) { return; }

        var caller = Edge?.Current;
        if (caller is null
            || caller.IsApp
            || caller.RemoteVerified
            || caller.Agency is Agency.Delegated { Delegate: "remote" }
            || AppPrincipal.IsApp(caller.For?.Principal))
        {
            return;
        }

        var brainScope = new BrainId(brain);
        if (!string.Equals(caller.Brain.Value, brain, StringComparison.Ordinal) && caller.Actor is not Actor.Kernel) { return; }
        if (caller.Actor is Actor.Person && !caller.IsPersonInPerson(brainScope) && !caller.IsOwnerPresent) { return; }
        if (caller.Actor is not (Actor.Person or Actor.Agent or Actor.Kernel or Actor.Module)) { return; }

        var appKey = CanonicalAppKey(brainScope, name, Key);
        var target = $"{UIVocabulary.ViewType}/{brain}/apps/{name}/*";
        var grant = Grant.Tuple($"brain:{brain}", AppPrincipal.Id(appKey), target, GrantRelations.Run);

        if (caller.Actor is Actor.Person && caller.IsPersonInPerson(brainScope))
        {
            await identityClient.GrantAsOwner(brain, grant).WaitAsync(cancellationToken).ConfigureAwait(true);
            return;
        }

        var owner = ports.Identity is { } directory ? await directory.OwnerOfBrain(brain, cancellationToken).ConfigureAwait(true) : null;
        if (caller.Actor is Actor.Person or Actor.Agent)
        {
            if (owner is null
                || !string.Equals(caller.For?.Principal, owner.OwnerPrincipalId, StringComparison.Ordinal)
                || !string.Equals(caller.For?.Account, owner.AccountId, StringComparison.Ordinal))
            {
                return;
            }
        }

        var principalId = owner?.OwnerPrincipalId ?? IntoChatOSNames.DefaultOwnerBrainId;
        var accountId = owner?.AccountId ?? IntoChatOSNames.DefaultOwnerBrainId;
        using var scope = Edge?.Enter(Edge.Person(principalId, accountId, brainScope));
        await identityClient.GrantAsOwner(brain, grant).WaitAsync(cancellationToken).ConfigureAwait(true);
    }

    private async Task RecordFeatureAsync()
    {
        var brain = BrainId();
        if (ports?.Kernel is not { } kernel || State.Manifest is null || brain.Length == 0) { return; }
        var feature = new Feature(Name(), State.Version, State.Origin?.Publisher ?? brain);
        await kernel.LoadFeature(brain, feature, []).ConfigureAwait(true);
    }

    private async Task EnsureAppPrincipalAsync()
    {
        if (ports?.Identity is not { } directory || State.Manifest is not { } manifest || !IsOwnerInPerson()) { return; }
        var brain = BrainId();
        try
        {
            var account = await directory.OwnerOfBrain(brain).ConfigureAwait(true);
            if (account is null) { return; }
            var principalId = AppPrincipal.Id(CanonicalAppKey(new BrainId(brain), Name(), Key));
            if (await directory.Membership(brain, principalId).ConfigureAwait(true) is { Role: MemberRole.App }) { return; }
            using (Edge?.EnterInProcess())
            {
                await directory.EnsureMember(new Member
                {
                    PrincipalId = principalId,
                    AccountId = account.AccountId,
                    BrainId = brain,
                    Role = MemberRole.App,
                    DisplayName = manifest.Title,
                    JoinedAt = clock.GetUtcNow(),
                }).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or UnauthorizedAccessException)
        {
            Warn_ensuring_optional_app_principal(logger, error);
        }
    }

    private async Task RemoveAppPrincipalAsync()
    {
        if (ports?.Identity is not { } directory || !IsOwnerInPerson()) { return; }
        var brain = BrainId();
        var principal = AppPrincipal.Id(CanonicalAppKey(new BrainId(brain), Name(), Key));
        try
        {
            var account = await directory.OwnerOfBrain(brain).ConfigureAwait(true);
            if (account is null || await directory.Membership(brain, principal).ConfigureAwait(true) is not { Role: MemberRole.App }) { return; }
            using (Edge?.EnterInProcess()) { await directory.RemovePrincipalMember(brain, principal).ConfigureAwait(true); }
        }
        catch (Exception error) when (error is InvalidOperationException or UnauthorizedAccessException)
        {
            Warn_removing_optional_app_principal(logger, error);
        }
    }

    private void VerifyCompiledProgramType(bool allowRetiredShipped)
    {
        if (!State.Settings.TryGetValue(AppTrust.CompiledTypeSetting, out var typeName) || string.IsNullOrWhiteSpace(typeName))
        {
            return;
        }
        var hosted = ports?.HostedAppTypes;
        var name = Name();
        var isUneditedShipped = BuiltInSoftware.Is(Describe(State, []), name);
        if (hosted is not null && isUneditedShipped && hosted.IsHostLoaded(name)) { return; }
        if (IntoChat.Sdk.Tools.Agents.Tools.ScreenOperationsCatalog.IsRegisteredScreenType(typeName)) { return; }
        if (allowRetiredShipped && isUneditedShipped && hosted is not null && !hosted.IsHostLoaded(name) && !BuiltInSoftware.Roots.Contains(name))
        {
            logger.LogInformation("Skipping restore of retired shipped app {App}; compiled type '{Type}' is no longer hosted.", Key, typeName);
            return;
        }
        throw new InvalidOperationException($"Compiled app type '{typeName}' could not be resolved.");
    }

    private static string CanonicalAppKey(BrainId brain, string name, string fallbackFullKey)
        => IntoChat.Sdk.Sandbox.Primitives.AppRef.IsValidName(name)
            ? IntoChat.Sdk.Sandbox.Primitives.AppRef.Of(brain, name).Key
            : fallbackFullKey;

    [LoggerMessage(Level = LogLevel.Warning, Message = "ensuring optional app principal")]
    private static partial void Warn_ensuring_optional_app_principal(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "removing optional app principal")]
    private static partial void Warn_removing_optional_app_principal(ILogger logger, Exception exception);
}
