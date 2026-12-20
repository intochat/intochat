using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Kernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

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
    private EdgeAuthority? Edge => services?.GetService<EdgeAuthority>();

    internal AppPackage? TryExtractPackage(AppState state)
        => AppPackageExtensions.TryFromFiles(
            appName(), state.Version, state.Files, state.Manifest?.Title,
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
        var settingsJson = JsonSerializer.Serialize(readState().Settings, WorkspaceJsonContext.Default.DictionaryStringString);
        var deployment = await bridge.DeployPackageAsync(
            brainId(), compiledPackage, compiled.AssemblyBytes, null, settingsJson, cancellationToken).ConfigureAwait(true);
        if (!deployment.Succeeded)
        {
            throw new InvalidOperationException(deployment.Error ?? $"Sandbox failed to deploy '{name}'.");
        }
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
        if (services?.GetService<ICapabilityBroker>() is not { } broker || current.Manifest is not { } manifest || !isOwnerInPerson()) { return; }
        var brain = brainId();
        try
        {
            var directory = await broker.Identity().ConfigureAwait(true);
            var account = await directory.OwnerOfBrain(brain).ConfigureAwait(true);
            if (account is null) { return; }
            var principalId = AppPrincipal.Id(fullKey());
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
        if (services?.GetService<ICapabilityBroker>() is not { } broker || !isOwnerInPerson()) { return; }
        var brain = brainId();
        var principal = AppPrincipal.Id(fullKey());
        try
        {
            var directory = await broker.Identity().ConfigureAwait(true);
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
        var isUneditedShipped = ShippedApps.Is(describe(current, []), name);
        if (hosted is not null && isUneditedShipped && hosted.IsHostLoaded(name)) { return; }
        if (CompiledApps.IsRegisteredCompiledType(typeName)) { return; }
        if (allowRetiredShipped && isUneditedShipped && hosted is not null && !hosted.IsHostLoaded(name) && !ShippedApps.Roots.Contains(name))
        {
            logger.LogInformation("Skipping restore of retired shipped app {App}; compiled type '{Type}' is no longer hosted.", fullKey(), typeName);
            return;
        }
        throw new InvalidOperationException($"Compiled app type '{typeName}' could not be resolved.");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "ensuring optional app principal")]
    private static partial void Warn_ensuring_optional_app_principal(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "removing optional app principal")]
    private static partial void Warn_removing_optional_app_principal(ILogger logger, Exception exception);
}
