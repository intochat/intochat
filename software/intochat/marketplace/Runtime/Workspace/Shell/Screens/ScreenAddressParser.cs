using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI.Host.Protocol.Screens;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI.Views;
using HostAppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;
using HostUnitAlias = IntoChat.Sdk.Sandbox.Primitives.UnitAlias;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Screens;

internal static class ScreenAddressParser
{
    internal static bool AreRequiredSlotsHosted(NeuronId screenId, IHostedNeuronTypes? hostedNeurons)
    {
        if (hostedNeurons is null) { return true; }
        if (!hostedNeurons.TryGetNeuronClass(screenId.Type, out var screenClass) || screenClass is null) { return true; }
        return AppAvailability.Evaluate(screenClass, hostedNeurons.IsHosted, hostedNeurons.IsContractHosted) is AppAvailability.Ready;
    }

    public static async Task<NeuronId[]> ScreenCandidatesAsync(
        BrainId brainId, string appId, string normalizedApp, string kind, IScreenTargetResolver? resolver, CancellationToken ct = default)
    {
        if (resolver is not null)
        {
            var resolved = await ScreenViewResolver.ResolveAsync(brainId, normalizedApp, resolver, hosted: null, ct);
            return resolved is { Kind: not ScreenResolutionKind.Confirmation and not ScreenResolutionKind.NotLoaded, ScreenId: { } id } ? [id] : [];
        }

        var unit = new NeuronId(brainId, normalizedApp, "default");
        if (string.Equals(kind, IScreenTargetResolver.AgentAppKind, StringComparison.Ordinal)) { return [new NeuronId(brainId, "app.ino", "default")]; }
        if (string.Equals(kind, IScreenTargetResolver.UnitKind, StringComparison.Ordinal)) { return [unit]; }
        var viewName = appId.Contains('/', StringComparison.Ordinal) ? appId : HostAppRef.Of(brainId, normalizedApp).ViewKey;
        var view = PlainNeuronContracts.IdOf(typeof(IView), viewName);
        return !normalizedApp.Contains('.', StringComparison.Ordinal) || normalizedApp.StartsWith("app.", StringComparison.Ordinal)
            ? [new NeuronId(brainId, normalizedApp.StartsWith("app.", StringComparison.Ordinal) ? normalizedApp : "app." + normalizedApp, "default"), view, unit]
            : [view, unit];
    }

    public static string? AppOf(string scope, string view)
    {
        if (!BrainId.IsValid(scope)) { return null; }
        var brainId = new BrainId(scope);
        if (HostAppRef.TryParse(brainId, view, out var direct)) { return direct.Key; }
        var parts = view.Split('/');
        return parts.Length > 3 && parts[0] == scope && parts[1] == "apps" && HostAppRef.TryOf(brainId, parts[2], out var owning)
            ? owning.Key
            : null;
    }

    public static string? ScreenAlias(string scope, string name)
    {
        if (!BrainId.IsValid(scope)) { return null; }
        var withoutView = name.EndsWith("/view", StringComparison.Ordinal) ? name[..^5] : name;
        return HostAppRef.TryParse(new BrainId(scope), withoutView, out var app) ? AppAliases.ScreenAlias(app.Name) : null;
    }

    public static string? UnitAlias(string scope, string name) =>
        name.StartsWith(scope + "/", StringComparison.Ordinal)
        && BrainId.IsValid(scope)
        && HostUnitAlias.TryFromAddress(new BrainId(scope), name, out var alias)
            ? alias.Value
            : null;

    public static NeuronId UnitState(BrainId brainId, string alias)
        => HostUnitAlias.TryParse(alias, out var unit) ? unit.StateNeuron(brainId) : new(brainId, alias, "default");

    public static bool OwnsUi(string scope, string name)
        => (name.StartsWith(scope + "/", StringComparison.Ordinal)
            && name.Split('/') is [_, "apps" or "images" or "applications" or "units", ..])
            || UnitAlias(scope, name) is not null;

    public static string NormalizeAppId(string brain, string app)
        => AppAliases.Normalize(NormalizeAppIdCore(brain, app));

    private static string NormalizeAppIdCore(string brain, string app)
    {
        if (BrainId.IsValid(brain) && HostAppRef.TryParse(new BrainId(brain), app, out var appRef)) { return appRef.Name; }
        var prefix = brain + "/units/";
        if (app.StartsWith(prefix, StringComparison.Ordinal)) { return app[prefix.Length..]; }
        prefix = brain + "/";
        if (app.StartsWith(prefix, StringComparison.Ordinal)) { return app[prefix.Length..]; }
        if (app.StartsWith("apps/", StringComparison.Ordinal)) { return app[5..]; }
        if (app.StartsWith("app.", StringComparison.Ordinal)) { return app[4..]; }
        return app;
    }
}
