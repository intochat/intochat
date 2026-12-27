using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Software.UI.Contracts;
using IntoChat.Software.UI.Internal;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
using Microsoft.Extensions.Logging;
using HostAppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;
using HostUnitAlias = IntoChat.Sdk.Sandbox.Primitives.UnitAlias;

namespace IntoChat.Software.UI.Internal.Shell.Screens;

internal sealed partial class ScreenTargetResolver(
    INeuronProxies proxies,
    IEnumerable<IHostedAppTypes> hosted,
    IEnumerable<IHostedNeuronTypes>? hostedNeurons = null,
    ILogger<ScreenTargetResolver>? logger = null) : IScreenTargetResolver
{
    internal const string DynamicScreenKind = "dynamic";
    private readonly IHostedAppTypes[] _hosted = hosted?.ToArray() ?? [];
    private readonly IHostedNeuronTypes[] _hostedNeurons = hostedNeurons?.ToArray() ?? [];

    public async Task<ScreenTarget?> ResolveAsync(BrainId brainId, string appName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(appName)) { return null; }
        if (appName.Contains('/', StringComparison.Ordinal) && HostUnitAlias.TryFromAddress(brainId, appName.Trim(), out var addressed))
        {
            return new ScreenTarget(addressed.StateNeuron(brainId), IScreenTargetResolver.UnitKind);
        }

        var normalized = NormalizeName(brainId, appName);
        if (string.IsNullOrWhiteSpace(normalized)) { return null; }
        if (string.Equals(normalized, IScreenTargetResolver.ConfirmationsKind, StringComparison.OrdinalIgnoreCase))
        {
            return new ScreenTarget(new NeuronId(brainId, "confirmations", "default"), IScreenTargetResolver.ConfirmationsKind);
        }

        var screenType = AppAliases.ScreenAlias(normalized);
        if (_hostedNeurons.Length > 0 ? IsHostedScreenNeuron(screenType) : (_hosted.Length > 0 && IsCompiledHostApp(screenType)))
        {
            return new ScreenTarget(new NeuronId(brainId, screenType, "default"), IScreenTargetResolver.CompiledScreenKind);
        }

        return await ResolveAppOrDynamicOrUnitAsync(brainId, normalized, ct);
    }

    private async Task<ScreenTarget?> ResolveAppOrDynamicOrUnitAsync(BrainId brainId, string normalized, CancellationToken ct)
    {
        if (HostAppRef.TryOf(brainId, normalized, out var appRef))
        {
            if (await TryResolveAppAsync(brainId, appRef, ct) is { } appTarget) { return appTarget; }
        }

        if (HostUnitAlias.TryParse(normalized, out var unit)
            && (_hostedNeurons.Length == 0 || IsHostedScreenNeuron(unit.StateNeuron(brainId).Type))
            && await Published(() => proxies.Get<IScreen>(unit.StateNeuron(brainId)).Read(unit.Value), $"unit '{unit.Value}'", ct))
        {
            return new ScreenTarget(unit.StateNeuron(brainId), IScreenTargetResolver.UnitKind);
        }
        return null;
    }

    private async Task<ScreenTarget?> TryResolveAppAsync(BrainId brainId, HostAppRef appRef, CancellationToken ct)
    {
        try
        {
            var snapshot = await proxies.Get<IApp>(PlainNeuronContracts.IdOf(typeof(IApp), appRef.Key)).Read().WaitAsync(ct);
            if (snapshot?.Manifest?.Agent is not null)
            {
                return new ScreenTarget(new NeuronId(brainId, "app.ino", "default"), IScreenTargetResolver.AgentAppKind);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnRuntimeAppReadFailed(logger, ex, appRef.Name); }
        }

        var viewId = new NeuronId(brainId, UIVocabulary.ViewType, appRef.ViewPath);
        return await Published(() => proxies.Get<IView>(viewId).Read(), $"view of '{appRef.Name}'", ct)
            ? new ScreenTarget(viewId, IScreenTargetResolver.ViewKind)
            : null;
    }

    private bool IsHostedScreenNeuron(string neuronType) => _hostedNeurons.Any(item => item.IsHosted(neuronType));

    private async Task<bool> Published(Func<Task<PublishedView?>> read, string what, CancellationToken ct)
    {
        try { return await read().WaitAsync(ct) is not null; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnPublishedReadFailed(logger, ex, what); }
            return false;
        }
    }

    private bool IsCompiledHostApp(string screenType)
    {
        var name = screenType.StartsWith("app.", StringComparison.Ordinal) ? screenType["app.".Length..] : screenType;
        return _hosted.Any(item => item.IsHostLoaded(name));
    }

    private static string NormalizeName(BrainId brainId, string raw)
    {
        var candidate = raw.Trim();
        if (candidate.EndsWith("/view", StringComparison.Ordinal)) { candidate = candidate[..^5]; }
        return ScreenViewResolver.NormalizeAppId(brainId.Value, candidate);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read runtime app '{AppName}' while resolving screen target.")]
    private static partial void WarnRuntimeAppReadFailed(ILogger logger, Exception exception, string appName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read dynamic screen '{DynamicKey}' while resolving screen target.")]
    private static partial void WarnDynamicScreenReadFailed(ILogger logger, Exception exception, string dynamicKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the {What} while resolving screen target.")]
    private static partial void WarnPublishedReadFailed(ILogger logger, Exception exception, string what);
}
