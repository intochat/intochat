using IntoChat.Software.UI.Internal;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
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

internal enum ScreenResolutionKind
{
    Screen,
    View,
    Unit,
    Confirmation,
    NotLoaded,
}

internal sealed partial record ResolvedScreen(
    ScreenResolutionKind Kind,
    NeuronId? ScreenId = null,
    bool IsAgentApp = false);

internal static partial class ScreenViewResolver
{
    public static async Task<ResolvedScreen?> ResolveAsync(
        BrainId brainId, string address, IScreenTargetResolver? resolver,
        IHostedAppTypes? hosted, CancellationToken ct = default, IHostedNeuronTypes? hostedNeurons = null)
    {
        if (string.IsNullOrWhiteSpace(address)) { return null; }
        if (resolver is not null && await ResolveViaTargetResolverAsync(brainId, address, resolver, hostedNeurons, ct) is { } targeted)
        {
            return targeted;
        }
        if (UnitAlias(brainId.Value, address) is { } unit) { return new ResolvedScreen(ScreenResolutionKind.Unit, UnitState(brainId, unit)); }
        if (string.Equals(address, IScreenTargetResolver.ConfirmationsKind, StringComparison.OrdinalIgnoreCase))
        {
            return new ResolvedScreen(ScreenResolutionKind.Confirmation, new NeuronId(brainId, "confirmations", "default"));
        }
        if (ScreenAlias(brainId.Value, address) is { } screenAlias)
        {
            return ResolveScreenAlias(brainId, address, screenAlias, hosted, hostedNeurons);
        }
        return ResolveBareOrAppAddress(brainId, address, hosted, hostedNeurons);
    }

    internal static bool AreRequiredSlotsHosted(NeuronId screenId, IHostedNeuronTypes? hostedNeurons)
        => ScreenAddressParser.AreRequiredSlotsHosted(screenId, hostedNeurons);

    public static async Task<PublishedView?> ReadUnitViewAsync(
        INeuronProxies brain, BrainId brainId, string unitAlias, ILogger? log, CancellationToken ct = default)
    {
        var unitView = await brain.Get<IViewReader>(UnitState(brainId, unitAlias)).Read(unitAlias).WaitAsync(ct);
        if (unitView is not null) { return unitView; }
        try { return await brain.Get<IScreen>(new NeuronId(brainId, unitAlias, "default")).Read().WaitAsync(ct); }
        catch (Exception error) when (error is InvalidOperationException or BindingException)
        {
            if (log is not null) { WarnScreenViewForUnitFailed(log, error); }
            return null;
        }
    }

    public static async Task<PublishedView?> TryReadScreenAsync(
        INeuronProxies brain, NeuronId screenId, ILogger? log, string logMessage, CancellationToken ct = default, IHostedNeuronTypes? hostedNeurons = null)
        => (await TryReadScreenOutcomeAsync(brain, screenId, log, logMessage, ct, hostedNeurons)).View;

    public static async Task<(PublishedView? View, Exception? Failure)> TryReadScreenOutcomeAsync(
        INeuronProxies brain, NeuronId screenId, ILogger? log, string logMessage, CancellationToken ct = default, IHostedNeuronTypes? hostedNeurons = null)
    {
        if (!AreRequiredSlotsHosted(screenId, hostedNeurons)) { return (null, null); }
        try
        {
            var screen = brain.Get<IScreen>(screenId);
            var pub = await screen.Read().WaitAsync(ct);
            pub ??= await screen.Open().WaitAsync(ct);
            if (pub is null)
            {
                var appPrefix = screenId.Type.StartsWith("app.", StringComparison.Ordinal) ? screenId.Type["app.".Length..] : screenId.Type;
                await screen.Request($"{appPrefix}.open", ScreenTreeHelpers.EmptyObject).WaitAsync(ct);
                pub = await screen.Read().WaitAsync(ct);
            }
            return (pub, null);
        }
        catch (BindingException error)
        {
            if (log is not null) { WarnScreenReadFailed(log, error, logMessage); }
            return (null, null);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            if (log is not null) { WarnScreenReadFailed(log, error, logMessage); }
            return (null, error);
        }
    }

    public static async Task<PublishedView?> TryReadUnitReaderAsync(
        INeuronProxies brain, BrainId brainId, string unitAlias, ILogger? log, string logMessage, CancellationToken ct = default)
    {
        try { return await brain.Get<IViewReader>(UnitState(brainId, unitAlias)).Read(unitAlias).WaitAsync(ct); }
        catch (Exception error) when (error is InvalidOperationException or BindingException or ArgumentException)
        {
            if (log is not null) { WarnUnitViewReadFailed(log, error, logMessage); }
            return null;
        }
    }

    public static Task<NeuronId[]> ScreenCandidatesAsync(
        BrainId brainId, string appId, string normalizedApp, string kind, IScreenTargetResolver? resolver, CancellationToken ct = default)
        => ScreenAddressParser.ScreenCandidatesAsync(brainId, appId, normalizedApp, kind, resolver, ct);

    public static string? AppOf(string scope, string view) => ScreenAddressParser.AppOf(scope, view);
    public static string? ScreenAlias(string scope, string name) => ScreenAddressParser.ScreenAlias(scope, name);
    public static string? UnitAlias(string scope, string name) => ScreenAddressParser.UnitAlias(scope, name);
    public static NeuronId UnitState(BrainId brainId, string alias) => ScreenAddressParser.UnitState(brainId, alias);
    public static bool OwnsUi(string scope, string name) => ScreenAddressParser.OwnsUi(scope, name);
    public static string NormalizeAppId(string brain, string app) => ScreenAddressParser.NormalizeAppId(brain, app);

    private static async Task<ResolvedScreen?> ResolveViaTargetResolverAsync(
        BrainId brainId, string address, IScreenTargetResolver resolver, IHostedNeuronTypes? hostedNeurons, CancellationToken ct)
    {
        var resolved = await resolver.ResolveAsync(brainId, address, ct);
        if (resolved is null) { return null; }
        if (resolved.Kind == IScreenTargetResolver.CompiledScreenKind && !AreRequiredSlotsHosted(resolved.ScreenId, hostedNeurons))
        {
            return new ResolvedScreen(ScreenResolutionKind.NotLoaded, resolved.ScreenId);
        }
        if (resolved.Kind is IScreenTargetResolver.UnitKind && !(hostedNeurons?.IsHosted(resolved.ScreenId.Type) ?? true)) { return null; }

        return resolved.Kind switch
        {
            IScreenTargetResolver.ConfirmationsKind => new ResolvedScreen(ScreenResolutionKind.Confirmation, resolved.ScreenId),
            IScreenTargetResolver.CompiledScreenKind or ScreenTargetResolver.DynamicScreenKind => new ResolvedScreen(ScreenResolutionKind.Screen, resolved.ScreenId),
            IScreenTargetResolver.AgentAppKind => new ResolvedScreen(ScreenResolutionKind.Screen, resolved.ScreenId, IsAgentApp: true),
            IScreenTargetResolver.ViewKind => new ResolvedScreen(ScreenResolutionKind.View, resolved.ScreenId),
            IScreenTargetResolver.UnitKind => new ResolvedScreen(ScreenResolutionKind.Unit, resolved.ScreenId),
            _ => new ResolvedScreen(ScreenResolutionKind.Screen, resolved.ScreenId),
        };
    }

    private static ResolvedScreen ResolveScreenAlias(
        BrainId brainId, string address, string screenAlias, IHostedAppTypes? hosted, IHostedNeuronTypes? hostedNeurons)
    {
        var withoutView = address.EndsWith("/view", StringComparison.Ordinal) ? address[..^5] : address;
        var appKey = AppOf(brainId.Value, withoutView);
        var isHostedNeuron = hostedNeurons?.IsHosted(screenAlias) ?? false;
        if (!isHostedNeuron && appKey is not null && !(hosted?.IsHostLoaded(appKey) ?? true))
        {
            return new ResolvedScreen(ScreenResolutionKind.NotLoaded);
        }
        var screenId = new NeuronId(brainId, screenAlias, "default");
        return AreRequiredSlotsHosted(screenId, hostedNeurons)
            ? new ResolvedScreen(ScreenResolutionKind.Screen, screenId)
            : new ResolvedScreen(ScreenResolutionKind.NotLoaded, screenId);
    }

    private static ResolvedScreen? ResolveBareOrAppAddress(
        BrainId brainId, string address, IHostedAppTypes? hosted, IHostedNeuronTypes? hostedNeurons)
    {
        if (address.Contains('/', StringComparison.Ordinal) || (address.Contains('.', StringComparison.Ordinal) && !address.StartsWith("app.", StringComparison.Ordinal)))
        {
            return null;
        }
        var bareName = address.StartsWith("app.", StringComparison.Ordinal) ? address["app.".Length..] : address;
        if (HostAppRef.TryOf(brainId, bareName, out var appRef) && !(hosted?.IsHostLoaded(appRef.Key) ?? true))
        {
            return new ResolvedScreen(ScreenResolutionKind.NotLoaded);
        }
        var screenId = address.StartsWith("app.", StringComparison.Ordinal)
            ? new NeuronId(brainId, address, "default")
            : HostUnitAlias.TryParse(bareName, out var screenUnit)
                ? screenUnit.ScreenNeuron(brainId)
                : new NeuronId(brainId, "app." + bareName, "default");
        return AreRequiredSlotsHosted(screenId, hostedNeurons)
            ? new ResolvedScreen(ScreenResolutionKind.Screen, screenId)
            : new ResolvedScreen(ScreenResolutionKind.NotLoaded, screenId);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Screen view for unit could not be read.")]
    private static partial void WarnScreenViewForUnitFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{LogMessage}")]
    private static partial void WarnScreenReadFailed(ILogger logger, Exception exception, string logMessage);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{LogMessage}")]
    private static partial void WarnUnitViewReadFailed(ILogger logger, Exception exception, string logMessage);
}
