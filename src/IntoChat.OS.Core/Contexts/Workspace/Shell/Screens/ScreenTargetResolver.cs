using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Views;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using HostAppRef = IntoChat.OS.Host.Primitives.AppRef;
using HostUnitAlias = IntoChat.OS.Host.Primitives.UnitAlias;

namespace IntoChat.OS.Modules.Flutter.Screens;

internal sealed partial class ScreenTargetResolver(
    INeuronProxies proxies,
    IEnumerable<IHostedAppTypes> hosted,
    IEnumerable<IHostedNeuronTypes>? hostedNeurons = null,
    ILogger<ScreenTargetResolver>? logger = null) : IScreenTargetResolver
{
    internal const string DynamicScreenKind = "dynamic";
    private readonly IHostedAppTypes[] _hosted = hosted?.ToArray() ?? [];
    private readonly IHostedNeuronTypes[] _hostedNeurons = hostedNeurons?.ToArray() ?? [];
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<ScreenTargetResolver>.Instance;

    public async Task<ScreenTarget?> ResolveAsync(BrainId brainId, string appName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(appName))
        {
            return null;
        }

        // A unit address ({brain}/{alias}, {brain}/units/{alias}, optionally ending in /view) names the unit's state neuron.
        if (appName.Contains('/', StringComparison.Ordinal) && HostUnitAlias.TryFromAddress(brainId, appName.Trim(), out var addressed))
        {
            return new ScreenTarget(addressed.StateNeuron(brainId), IScreenTargetResolver.UnitKind);
        }

        var normalized = NormalizeName(brainId, appName);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        if (string.Equals(normalized, IScreenTargetResolver.ConfirmationsKind, StringComparison.OrdinalIgnoreCase))
        {
            return new ScreenTarget(new NeuronId(brainId, "confirmations", "default"), IScreenTargetResolver.ConfirmationsKind);
        }

        var screenType = AppAliases.ScreenAlias(normalized);
        var isCompiledScreen = _hostedNeurons.Length > 0
            ? IsHostedScreenNeuron(screenType)
            : (_hosted.Length > 0 && IsCompiledHostApp(screenType));
        if (isCompiledScreen)
        {
            return new ScreenTarget(new NeuronId(brainId, screenType, "default"), IScreenTargetResolver.CompiledScreenKind);
        }

        if (HostAppRef.TryOf(brainId, normalized, out var appRef))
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
                Warn_Could_not_read_runtime_app_while_res(_logger, ex, appRef.Name);
            }

            // A sandboxed app publishes its view to a view neuron; that neuron takes the app's commands.
            var viewId = new NeuronId(brainId, UIVocabulary.ViewType, appRef.ViewPath);
            if (await Published(() => proxies.Get<IView>(viewId).Read(), $"view of '{appRef.Name}'", ct))
            {
                return new ScreenTarget(viewId, IScreenTargetResolver.ViewKind);
            }
        }

        // A runtime-composed VibeOS dynamic screen (`screen.dynamic`) takes commands directly.
        if (_hostedNeurons.Length == 0 || IsHostedScreenNeuron(IDynamicScreen.TypeName))
        {
            var dynamicKey = normalized.StartsWith(IDynamicScreen.TypeName + "/", StringComparison.Ordinal)
                ? normalized[(IDynamicScreen.TypeName.Length + 1)..]
                : normalized;
            if (!string.IsNullOrWhiteSpace(dynamicKey) && !dynamicKey.Contains('/', StringComparison.Ordinal))
            {
                var dynamicId = new NeuronId(brainId, IDynamicScreen.TypeName, dynamicKey);
                try
                {
                    var spec = await proxies.Get<IDynamicScreen>(dynamicId).ReadSpec().WaitAsync(ct);
                    if (spec is not null)
                    {
                        return new ScreenTarget(dynamicId, DynamicScreenKind);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Warn_Could_not_read_dynamic_screen_while_res(_logger, ex, dynamicKey);
                }
            }
        }

        // An app name no app claims, but a unit with that alias has a view: the unit takes the commands.
        if (HostUnitAlias.TryParse(normalized, out var unit)
            && (_hostedNeurons.Length == 0 || IsHostedScreenNeuron(unit.StateNeuron(brainId).Type))
            && await Published(() => proxies.Get<IViewReader>(unit.StateNeuron(brainId)).Read(unit.Value), $"unit '{unit.Value}'", ct))
        {
            return new ScreenTarget(unit.StateNeuron(brainId), IScreenTargetResolver.UnitKind);
        }

        return null;
    }

    private bool IsHostedScreenNeuron(string neuronType)
    {
        foreach (var item in _hostedNeurons)
        {
            if (item.IsHosted(neuronType))
            {
                return true;
            }
        }

        return false;
    }

    // Whether the read returns a view; a neuron type this brain does not host reads as none.
    private async Task<bool> Published(Func<Task<PublishedView?>> read, string what, CancellationToken ct)
    {
        try
        {
            return await read().WaitAsync(ct) is not null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_Could_not_read_the_while_resolving_s(_logger, ex, what);
            return false;
        }
    }

    private bool IsCompiledHostApp(string screenType)
    {
        var name = screenType.StartsWith("app.", StringComparison.Ordinal) ? screenType["app.".Length..] : screenType;
        foreach (var item in _hosted)
        {
            if (item.IsHostLoaded(name))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeName(BrainId brainId, string raw)
    {
        var candidate = raw.Trim();
        if (candidate.EndsWith("/view", StringComparison.Ordinal))
        {
            candidate = candidate[..^5];
        }

        return ScreenViewResolver.NormalizeAppId(brainId.Value, candidate);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read runtime app '{Value0}' while resolving screen target.")]
    private static partial void Warn_Could_not_read_runtime_app_while_res(ILogger logger, Exception exception, object Value0);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read dynamic screen '{Value0}' while resolving screen target.")]
    private static partial void Warn_Could_not_read_dynamic_screen_while_res(ILogger logger, Exception exception, object Value0);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the {what} while resolving screen target.")]
    private static partial void Warn_Could_not_read_the_while_resolving_s(ILogger logger, Exception exception, string what);
}
