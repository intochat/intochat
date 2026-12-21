using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Microsoft.Playwright;

internal sealed class CloudSkyDiveBrowserTransport(
    Uri skyDiveWsUri,
    string computeEntitlementToken,
    PlaywrightModuleOptions apps,
    IBrainCapabilityPolicy? capabilityPolicy = null,
    Caller? caller = null,
    WritePlan? pendingWritePlan = null) : IBrowserPageSession
{
    private readonly ClientWebSocket _ws = new();
    private readonly SemaphoreSlim _ioGate = new(1, 1);
    private string? _url;
    private string? _title;
    private int _disposed;

    public bool Connected => Volatile.Read(ref _disposed) == 0 && _ws.State == WebSocketState.Open;
    public string? Url => Connected ? _url : null;
    public string? Title => Connected ? _title : null;

    public async Task ConnectAsync(CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(skyDiveWsUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(computeEntitlementToken);
        _ws.Options.SetRequestHeader("Authorization", $"Bearer {computeEntitlementToken.Trim()}");
        await _ws.ConnectAsync(skyDiveWsUri, ct).ConfigureAwait(false);
    }

    public Task<BrowserObservation> NavigateAsync(string url, CancellationToken ct)
    {
        if (!apps.IsAppPage(url))
        {
            _ = PublicBrowserNetwork.PublicUri(url);
        }

        _url = url;
        return ExecuteCommandAsync("navigate", url, null, $"Navigate to {url}", true, ct);
    }

    public Task<BrowserObservation> SnapshotAsync(CancellationToken ct)
        => ExecuteCommandAsync("snapshot", _url ?? string.Empty, null, "Read page snapshot", false, ct);

    public Task<BrowserObservation> ClickAsync(string selector, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selector);
        return ExecuteCommandAsync("click", selector, null, $"Click {selector}", true, ct);
    }

    public Task<BrowserObservation> FillAsync(string selector, string value, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selector);
        ArgumentNullException.ThrowIfNull(value);
        return ExecuteCommandAsync("fill", selector, value, $"Fill {selector}", true, ct);
    }

    public async Task<string> EvaluateAsync(string expression, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expression);
        if (!apps.IsAppPage(_url))
        {
            throw new InvalidOperationException("Evaluate runs only on the deployment's app pages.");
        }

        var obs = await ExecuteCommandAsync("evaluate", expression, null, "Evaluate page expression", true, ct).ConfigureAwait(false);
        return obs.Text;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) { return; }
        try
        {
            if (_ws.State == WebSocketState.Open)
            {
                await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (WebSocketException ex) { _ = ex; }
        _ws.Dispose();
        _ioGate.Dispose();
    }

    private async Task<BrowserObservation> ExecuteCommandAsync(
        string command,
        string target,
        string? value,
        string hint,
        bool requiresWrite,
        CancellationToken ct)
    {
        await _ioGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!Connected) { throw new InvalidOperationException("Cloud SkyDive session is disconnected."); }
            var frame = BuildFrameJson(command, target, value, hint);
            await SendTextAsync(frame, ct).ConfigureAwait(false);
            var reply = await ReceiveTextAsync(ct).ConfigureAwait(false);
            return await HandleServerReplyAsync(reply, hint, requiresWrite, ct).ConfigureAwait(false);
        }
        finally { _ioGate.Release(); }
    }

    private async Task<BrowserObservation> HandleServerReplyAsync(string json, string hint, bool requiresWrite, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var msgType = root.TryGetProperty("type", out var t) ? t.GetString() : null;
        if (string.Equals(msgType, "error", StringComparison.Ordinal))
        {
            var err = root.TryGetProperty("message", out var m) ? m.GetString() : "cloud_skydive_error";
            throw new InvalidOperationException($"Cloud SkyDive rejected action: {err}");
        }

        if (string.Equals(msgType, "ino_action_proposal", StringComparison.Ordinal))
        {
            return await ConfirmAndAckProposalAsync(root, hint, requiresWrite, ct).ConfigureAwait(false);
        }

        _url = root.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : _url;
        _title = root.TryGetProperty("title", out var ti) && ti.ValueKind == JsonValueKind.String ? ti.GetString() : _title;
        var text = root.TryGetProperty("text", out var tx) && tx.ValueKind == JsonValueKind.String ? tx.GetString() ?? string.Empty : json;
        return new BrowserObservation(_url ?? string.Empty, _title ?? string.Empty, text, []);
    }

    private async Task<BrowserObservation> ConfirmAndAckProposalAsync(JsonElement root, string hint, bool requiresWrite, CancellationToken ct)
    {
        var actionId = root.TryGetProperty("actionId", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
        var label = root.TryGetProperty("label", out var lblEl) ? lblEl.GetString() : hint;
        var approved = await AuthorizeSkyDiveProposalAsync(actionId, label, requiresWrite, ct).ConfigureAwait(false);
        await SendTextAsync(BuildDecisionJson(actionId, approved), ct).ConfigureAwait(false);
        var ackJson = await ReceiveTextAsync(ct).ConfigureAwait(false);
        if (!approved)
        {
            throw new UnauthorizedAccessException("Cloud SkyDive action denied locally by brain capability policy.");
        }

        return new BrowserObservation(_url ?? string.Empty, _title ?? string.Empty, ackJson, []);
    }

    private async Task<bool> AuthorizeSkyDiveProposalAsync(string actionId, string? label, bool requiresWrite, CancellationToken ct)
    {
        var plan = requiresWrite ? (pendingWritePlan ?? new WritePlan(WriteKind.WriteFile, null, null, label ?? actionId) { RequiresPerson = true }) : null;
        if (plan?.RequiresPerson == true && (caller is null || !caller.IsPersonInPerson(caller.Brain)))
        {
            return false;
        }

        if (capabilityPolicy is not null && caller is not null)
        {
            var decision = await capabilityPolicy.EvaluateAsync(caller.Brain.Value, BrainCapability.BuiltInApp, label ?? actionId, ct).ConfigureAwait(false);
            return decision.Allowed;
        }

        return true;
    }

    private Task SendTextAsync(string text, CancellationToken ct)
        => _ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, ct);

    private async Task<string> ReceiveTextAsync(CancellationToken ct)
    {
        var buf = new byte[64 * 1024];
        var res = await _ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
        if (res.MessageType == WebSocketMessageType.Close)
        {
            throw new InvalidOperationException($"Cloud SkyDive WebSocket closed: {res.CloseStatusDescription ?? "closed"}.");
        }

        return res.Count > 0 ? Encoding.UTF8.GetString(buf, 0, res.Count) : "{}";
    }

    private static string BuildFrameJson(string command, string target, string? value, string hint)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("type", "frame");
            w.WriteString("command", command);
            w.WriteString("target", target);
            w.WriteString("hint", hint);
            if (value is not null) { w.WriteString("value", value); }
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static string BuildDecisionJson(string actionId, bool approved)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("type", "ino_action_decision");
            w.WriteString("actionId", actionId);
            w.WriteBoolean("approved", approved);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
