using System.Security;
using IntoChat.UI;
using IntoChat.UI.Protocol.Views;
using IntoChat.UI.VibeOs;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Marketplace.Runtime.Workspace.VibeOs;

[GrainType("vibe.studio")]
public sealed class VibeAppStudio : Grain, IVibeAppStudio
{
    private readonly TimeProvider _timeProvider;
    private readonly IBrain? _brain;
    private readonly string _brainName;
    private readonly Dictionary<string, ComposedApp> _apps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, VibePinnedApp> _pinned = new(StringComparer.OrdinalIgnoreCase);

    public VibeAppStudio(TimeProvider? timeProvider = null, IBrain? brain = null, string? brainName = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _brain = brain;
        _brainName = !string.IsNullOrWhiteSpace(brainName)
            ? brainName.Trim()
            : brain?.Id.Value ?? "default";
    }

    public async Task<VibeComposeResult> ComposeAsync(VibeComposeRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        var appId = NormalizeId(request.AppId, nameof(request));
        var viewAddress = FormatViewAddress(appId);
        var wired = ToSet(request.WiredActions);
        var consented = request.ConsentedPermissions is null ? null : ToSet(request.ConsentedPermissions);

        var doc = A2UiParser.Parse(request.A2UiMarkup, request.Title);
        var gate = DynamicScreenGate.Evaluate(doc, wired, consented);
        if (!gate.Allowed)
        {
            return new VibeComposeResult(appId, Accepted: false, Generation: 0, viewAddress, [.. gate.Violations]);
        }

        var nextGen = _apps.TryGetValue(appId, out var existing) ? existing.Generation + 1 : 1;
        var entry = new ComposedApp(
            appId,
            doc.Title,
            request.A2UiMarkup,
            doc.View,
            wired,
            consented ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            nextGen,
            ActionCount: 0,
            LastAction: null);
        _apps[appId] = entry;

        await PublishViewAsync(appId, nextGen, doc.View);
        return new VibeComposeResult(appId, Accepted: true, nextGen, viewAddress, []);
    }

    public async Task<VibeActionResult> ActAsync(string appId, string action, string? payloadJson = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var normalized = NormalizeId(appId, nameof(appId));
        if (!_apps.TryGetValue(normalized, out var entry))
        {
            return new VibeActionResult(normalized, action, Accepted: false, Generation: 0, Error: $"Unknown Vibe app '{normalized}'.");
        }

        if (string.IsNullOrWhiteSpace(action) || !entry.WiredActions.Contains(action))
        {
            return new VibeActionResult(normalized, action, Accepted: false, entry.Generation, Error: $"Action '{action}' is not wired for '{normalized}'.");
        }

        var nextGen = entry.Generation + 1;
        var nextCount = entry.ActionCount + 1;
        var updatedView = WithActionStatus(entry.View, action, nextCount);
        var updated = entry with
        {
            Generation = nextGen,
            ActionCount = nextCount,
            LastAction = action,
            View = updatedView,
        };
        _apps[normalized] = updated;

        await PublishViewAsync(normalized, nextGen, updatedView);
        return new VibeActionResult(normalized, action, Accepted: true, nextGen);
    }

    public Task<VibePinnedApp> PinAsAppAsync(string appId, string? title = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var normalized = NormalizeId(appId, nameof(appId));
        if (!_apps.TryGetValue(normalized, out var entry))
        {
            throw new KeyNotFoundException($"Vibe app '{normalized}' has not been composed.");
        }

        var pinnedTitle = string.IsNullOrWhiteSpace(title) ? entry.Title : title.Trim();
        var pinned = new VibePinnedApp(
            normalized,
            pinnedTitle,
            FormatViewAddress(normalized),
            entry.Markup,
            [.. entry.WiredActions],
            _timeProvider.GetUtcNow());
        _pinned[normalized] = pinned;
        return Task.FromResult(pinned);
    }

    public async Task<VibePinnedApp> ForkAppAsync(string sourceAppId, string prompt, string newAppId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var sourceId = NormalizeId(sourceAppId, nameof(sourceAppId));
        var targetId = NormalizeId(newAppId, nameof(newAppId));
        if (string.IsNullOrWhiteSpace(prompt))
        {
            throw new ArgumentException("Fork prompt is required.", nameof(prompt));
        }

        if (!_apps.TryGetValue(sourceId, out var source))
        {
            throw new KeyNotFoundException($"Source Vibe app '{sourceId}' was not found.");
        }

        var forkedMarkup = InjectForkPrompt(source.Markup, prompt.Trim());
        var compose = await ComposeAsync(
            new VibeComposeRequest(
                targetId,
                $"{source.Title} (Fork)",
                forkedMarkup,
                [.. source.WiredActions],
                [.. source.ConsentedPermissions]),
            ct);

        if (!compose.Accepted)
        {
            throw new InvalidOperationException($"Forked app '{targetId}' failed DynamicScreenGate: {string.Join(", ", compose.Violations)}");
        }

        var pinned = new VibePinnedApp(
            targetId,
            $"{source.Title} (Fork)",
            compose.ViewAddress,
            forkedMarkup,
            [.. source.WiredActions],
            _timeProvider.GetUtcNow(),
            ForkedFromAppId: sourceId,
            ForkPrompt: prompt.Trim());
        _pinned[targetId] = pinned;
        return pinned;
    }

    private string FormatViewAddress(string appId) => $"{_brainName}/{UIVocabulary.ViewType}/apps/{appId}/view";

    private async Task PublishViewAsync(string appId, long generation, View view)
    {
        if (_brain is null)
        {
            return;
        }

        var viewId = new NeuronId(new BrainId(_brainName), UIVocabulary.ViewType, $"apps/{appId}/view");
        var viewNeuron = _brain.Get<IView>(viewId);
        await viewNeuron.Publish(generation, view);
    }

    private static View WithActionStatus(View view, string action, int count)
    {
        var badge = new Badge($"Last action: {action} (#{count})", "done");
        var root = view.Root is Column col
            ? col with { Children = [.. col.Children, badge] }
            : new Column([view.Root, badge]);
        return view with { Root = root };
    }

    private static string InjectForkPrompt(string markup, string prompt)
    {
        var escaped = SecurityElement.Escape(prompt) ?? prompt;
        var note = $"<badge label=\"Fork: {escaped}\" tone=\"accent\" />";
        var closeIdx = markup.LastIndexOf("</a2ui>", StringComparison.OrdinalIgnoreCase);
        return closeIdx >= 0 ? markup.Insert(closeIdx, note) : $"{markup}{note}";
    }

    private static string NormalizeId(string raw, string paramName)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new ArgumentException("AppId is required.", paramName);
        }

        return raw.Trim().ToLowerInvariant();
    }

    private static HashSet<string> ToSet(IEnumerable<string>? items)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (items is null)
        {
            return set;
        }

        foreach (var item in items)
        {
            if (!string.IsNullOrWhiteSpace(item))
            {
                set.Add(item.Trim());
            }
        }

        return set;
    }

    private sealed record ComposedApp(
        string AppId,
        string Title,
        string Markup,
        View View,
        HashSet<string> WiredActions,
        HashSet<string> ConsentedPermissions,
        long Generation,
        int ActionCount,
        string? LastAction);
}
