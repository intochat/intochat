using IntoChat.Access;
using IntoChat.Capabilities;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Kernel;
using IntoChat.UI.Protocol;
using IntoChat.Modules.Identity.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps;

internal sealed partial class AppSandboxDeployer(
    IServiceProvider? services,
    ILogger<AppNeuron> logger,
    TimeProvider clock,
    Func<AppState> readState,
    Func<string> appName,
    Func<string> brainId,
    Func<string> fullKey,
    Func<bool> isOwnerInPerson)
{
    private CallerAuthority? Edge => services?.GetService<CallerAuthority>();

    internal AppPackage? TryExtractPackage(AppState state)
        => TryExtractPackage(appName(), state, logger);

    internal static AppPackage? TryExtractPackage(string name, AppState state, ILogger? logger = null)
        => AppPackageExtensions.TryFromFiles(
            name, state.Version, state.Files, state.Manifest?.Title,
            state.Manifest?.Description, state.Publisher ?? state.Origin?.Publisher, logger);

    internal async Task DeployPackageAsync(AppPackage package, CancellationToken cancellationToken)
    {
        var compiler = services?.GetService<IBehaviorScriptCompiler>();
        var bridge = services?.GetService<ISandboxRuntimeBridge>();
        if (compiler is null || bridge is null) { return; }
        var name = appName();
        var compiled = await compiler.CompilePackageAsync(package, cancellationToken).ConfigureAwait(true);
        if (!compiled.Succeeded)
        {
            throw new InvalidOperationException($"Failed to compile app '{name}': {string.Join("; ", compiled.Errors)}");
        }
        var compiledPackage = compiled.EnrichedPackage ?? package;
        await EnsureAppViewGrantAsync(cancellationToken).ConfigureAwait(true);
        var settingsJson = JsonSerializer.Serialize(readState().Settings, WorkspaceJsonContext.Default.DictionaryStringString);
        var deployment = await bridge.DeployPackageAsync(
            brainId(), compiledPackage, compiled.AssemblyBytes, null, settingsJson, cancellationToken).ConfigureAwait(true);
        if (!deployment.Succeeded)
        {
            throw new InvalidOperationException(deployment.Error ?? $"Sandbox failed to deploy '{name}'.");
        }
        var appRefKey = IntoChat.Host.Primitives.AppRef.Of(new BrainId(brainId()), name).Key;
        AppSignalDispatchBarrier.RegisterDeployedSignals(
            appRefKey,
            [
                .. compiledPackage.Needs.Signals,
                .. compiledPackage.Needs.Commands.Select(static c => c.Name),
                .. deployment.DiscoveredSignals,
                .. deployment.DiscoveredCommands,
            ]);
    }

    internal async Task EnsureAppViewGrantAsync(CancellationToken cancellationToken)
    {
        if (services?.GetService<IIdentityClient>() is not { } identityClient)
        {
            return;
        }

        var brain = brainId();
        var name = appName();
        if (string.IsNullOrWhiteSpace(brain) || string.IsNullOrWhiteSpace(name))
        {
            return;
        }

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
        if (!string.Equals(caller.Brain.Value, brain, StringComparison.Ordinal)
            && caller.Actor is not Actor.Kernel)
        {
            return;
        }

        if (caller.Actor is Actor.Person && !caller.IsPersonInPerson(brainScope) && !caller.IsOwnerPresent)
        {
            return;
        }

        if (caller.Actor is not (Actor.Person or Actor.Agent or Actor.Kernel or Actor.Module))
        {
            return;
        }

        var appKey = CanonicalAppKey(brainScope, name, fullKey());
        var target = $"{UIVocabulary.ViewType}/{brain}/apps/{name}/*";
        var grant = Grant.Tuple($"brain:{brain}", AppPrincipal.Id(appKey), target, GrantRelations.Run);

        if (caller.Actor is Actor.Person && caller.IsPersonInPerson(brainScope))
        {
            await identityClient.GrantAsOwner(brain, grant).WaitAsync(cancellationToken).ConfigureAwait(true);
            return;
        }

        var owner = services.GetService<IIdentity>() is { } directory
            ? await directory.OwnerOfBrain(brain, cancellationToken).ConfigureAwait(true)
            : null;
        if (caller.Actor is Actor.Person or Actor.Agent)
        {
            if (owner is null
                || !string.Equals(caller.For?.Principal, owner.OwnerPrincipalId, StringComparison.Ordinal)
                || !string.Equals(caller.For?.Account, owner.AccountId, StringComparison.Ordinal))
            {
                return;
            }
        }

        var principalId = owner?.OwnerPrincipalId ?? AccountSession.DefaultLogin;
        var accountId = owner?.AccountId ?? AccountSession.DefaultLogin;
        using var scope = Edge?.Enter(Edge.Person(principalId, accountId, brainScope));
        await identityClient.GrantAsOwner(brain, grant).WaitAsync(cancellationToken).ConfigureAwait(true);
    }

    internal async Task RecordFeatureAsync()
    {
        var current = readState();
        var brain = brainId();
        if (services?.GetService<IKernel>() is not { } kernel || current.Manifest is null || brain.Length == 0) { return; }
        var feature = new Feature(appName(), current.Version, current.Origin?.Publisher ?? brain);
        await kernel.LoadFeature(brain, feature, []).ConfigureAwait(true);
    }

    internal async Task EnsureAppPrincipalAsync()
    {
        var current = readState();
        if (services?.GetService<IIdentity>() is not { } directory || current.Manifest is not { } manifest || !isOwnerInPerson()) { return; }
        var brain = brainId();
        try
        {
            var account = await directory.OwnerOfBrain(brain).ConfigureAwait(true);
            if (account is null) { return; }
            var principalId = AppPrincipal.Id(CanonicalAppKey(new BrainId(brain), appName(), fullKey()));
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

    internal async Task RemoveAppPrincipalAsync()
    {
        if (services?.GetService<IIdentity>() is not { } directory || !isOwnerInPerson()) { return; }
        var brain = brainId();
        var principal = AppPrincipal.Id(CanonicalAppKey(new BrainId(brain), appName(), fullKey()));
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

    internal void VerifyCompiledProgramType(
        IHostedAppTypes? hostedAppTypes,
        Func<AppState, Dictionary<string, string>, AppSnapshot> describe,
        bool allowRetiredShipped)
    {
        var current = readState();
        if (!current.Settings.TryGetValue(AppTrust.CompiledTypeSetting, out var typeName) || string.IsNullOrWhiteSpace(typeName))
        {
            return;
        }
        var hosted = hostedAppTypes ?? services?.GetService<IHostedAppTypes>();
        var name = appName();
        var isUneditedShipped = BuiltInSoftware.Is(describe(current, []), name);
        if (hosted is not null && isUneditedShipped && hosted.IsHostLoaded(name)) { return; }
        if (!string.IsNullOrWhiteSpace(typeName) && IntoChat.Modules.AI.Agents.Tools.ScreenOperationsCatalog.IsRegisteredScreenType(typeName)) { return; }
        if (allowRetiredShipped && isUneditedShipped && hosted is not null && !hosted.IsHostLoaded(name) && !BuiltInSoftware.Roots.Contains(name))
        {
            logger.LogInformation("Skipping restore of retired shipped app {App}; compiled type '{Type}' is no longer hosted.", fullKey(), typeName);
            return;
        }
        throw new InvalidOperationException($"Compiled app type '{typeName}' could not be resolved.");
    }

    private static string CanonicalAppKey(BrainId brain, string name, string fallbackFullKey)
        => IntoChat.Host.Primitives.AppRef.IsValidName(name)
            ? IntoChat.Host.Primitives.AppRef.Of(brain, name).Key
            : fallbackFullKey;

    [LoggerMessage(Level = LogLevel.Warning, Message = "ensuring optional app principal")]
    private static partial void Warn_ensuring_optional_app_principal(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "removing optional app principal")]
    private static partial void Warn_removing_optional_app_principal(ILogger logger, Exception exception);
}
