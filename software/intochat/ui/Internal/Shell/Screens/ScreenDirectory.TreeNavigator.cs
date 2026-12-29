using System.Text.Json.Nodes;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Sdk.Tools.Approvals;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Software.UI.Contracts;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.UI.Internal.Shell.Screens;

internal sealed partial class ScreenDirectory
{
    private const int MaxChildDepth = 4;

    private async Task<(JsonElement View, long ChildGenerationDelta)> InlineChildrenAsync(JsonElement view)
    {
        if (!view.GetRawText().Contains("\"" + NeuronRef.ChildKind + "\"", StringComparison.Ordinal)) { return (view, 0L); }
        var root = JsonNode.Parse(view.GetRawText());
        if (root is null) { return (view, 0L); }
        var delta = await InlineAsync(root, "", 0);
        return (ScreenTreeHelpers.ParseElement(root.ToJsonString()), delta);
    }

    private async Task<(NeuronId Id, PublishedView View)?> TopScreenAsync(
        string brainId, string appId, string normalizedApp, string kind, CancellationToken ct = default)
    {
        if (!DigitalBrain.BrainId.IsValid(brainId)) { return null; }
        foreach (var id in await ScreenViewResolver.ScreenCandidatesAsync(new BrainId(brainId), appId, normalizedApp, kind, targetResolver, ct))
        {
            try
            {
                if (await ResolveNeuron<IScreen>(id).Read() is { } view) { return (id, view); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (logger is not null) { WarnCouldNotReadScreen(logger, ex, id); }
            }
        }
        return null;
    }

    private async Task<(string Path, PublishedView View, string Key)> NodeViewAsync(NeuronId screen, PublishedView top, string key)
    {
        var path = "";
        var view = top;
        var rest = key;
        for (var depth = 0; depth < MaxChildDepth && rest.IndexOf('/', StringComparison.Ordinal) is var slash and > 0; depth++)
        {
            var segment = rest[..slash];
            if (FindChild(view.View, segment) is null) { break; }
            path = path.Length == 0 ? segment : path + "/" + segment;
            view = await ResolveNeuron<IScreen>(screen).ReadChild(path) ?? throw new ActivationRefusedException(ActivationRefusedException.UnknownChild);
            rest = rest[(slash + 1)..];
        }
        return (path, view, rest);
    }

    private Task<ScreenApprovalItem[]> ExtractApprovalsAsync(string brain, string appId, JsonElement? root)
        => ScreenApprovalExtractor.ExtractApprovalsAsync(
            b => ResolveNeuron<IApprovals>(IApprovals.Key(b)),
            b => ResolveNeuron<IConfirmations>(IConfirmations.Key(b)),
            logger, brain, appId, root);

    private async Task<long> InlineAsync(JsonNode node, string prefix, int depth)
    {
        long delta = 0;
        if (node is JsonArray array)
        {
            foreach (var item in array.ToArray()) { if (item is not null) { delta += await InlineAsync(item, prefix, depth); } }
            return delta;
        }
        if (node is not JsonObject obj) { return 0; }
        if (ChildOf(obj) is { } child) { return await TryReplaceChildNodeAsync(obj, child, prefix, depth); }

        foreach (var (name, value) in obj.ToArray())
        {
            if (value is not null && name is not ("command" or "args" or "intent" or "resolve" or "onSubmit" or "onToggle" or "onSelect" or "onChange" or "onSave" or "onSearch" or "select" or "props"))
            {
                delta += await InlineAsync(value, prefix, depth);
            }
        }
        return delta;
    }

    private async Task<long> TryReplaceChildNodeAsync(JsonObject obj, (string Key, NeuronId Id) child, string prefix, int depth)
    {
        try
        {
            if (await ResolveNeuron<IScreen>(child.Id).Read() is not { } childView || !childView.View.TryGetProperty("root", out var childRoot)) { return 0; }
            var path = prefix + child.Key + "/";
            var inlined = JsonNode.Parse(childRoot.GetRawText())!.AsObject();
            PrefixKeys(inlined, path);
            var delta = Math.Max(0L, childView.Generation - 1);
            if (depth + 1 < MaxChildDepth) { delta += await InlineAsync(inlined, path, depth + 1); }
            if (obj["props"] is { } childProps) { inlined["props"] = childProps.DeepClone(); }
            obj.Clear();
            foreach (var (name, value) in inlined.ToArray()) { inlined.Remove(name); obj[name] = value; }
            return delta;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnChildReadFailed(logger, ex); }
            return 0;
        }
    }

    private static void PrefixKeys(JsonNode node, string path)
    {
        if (node is JsonArray array)
        {
            foreach (var item in array) { if (item is not null) { PrefixKeys(item, path); } }
            return;
        }
        if (node is not JsonObject obj) { return; }
        if (obj["key"] is JsonValue keyValue && keyValue.TryGetValue<string>(out var key)) { obj["key"] = path + key; }
        foreach (var (name, value) in obj.ToArray())
        {
            if (value is not null && name is not ("command" or "args" or "intent" or "resolve" or "onSubmit" or "onToggle" or "onSelect" or "onChange" or "onSave" or "onSearch" or "select" or "props")) { PrefixKeys(value, path); }
        }
    }

    private static (string Key, NeuronId Id)? ChildOf(JsonObject obj)
        => obj["kind"]?.GetValueKind() == JsonValueKind.String && (string?)obj["kind"] == "neuronRef"
            && obj["refKind"]?.GetValueKind() == JsonValueKind.String && (string?)obj["refKind"] == NeuronRef.ChildKind
            && obj["neuronUri"]?.GetValueKind() == JsonValueKind.String && NeuronId.TryParse((string?)obj["neuronUri"], out var id)
            && id.Key.LastIndexOf('/') is var slash and > 0
                ? (id.Key[(slash + 1)..], id)
                : null;

    private static NeuronId? FindChild(JsonElement view, string childKey)
    {
        var pending = new Stack<JsonElement>([view]);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (element.ValueKind == JsonValueKind.Object)
            {
                if (element.TryGetProperty("refKind", out var refKind) && refKind.ValueKind == JsonValueKind.String
                    && refKind.GetString() == NeuronRef.ChildKind
                    && element.TryGetProperty("neuronUri", out var uri) && uri.ValueKind == JsonValueKind.String
                    && NeuronId.TryParse(uri.GetString(), out var child) && child.Key.EndsWith("/" + childKey, StringComparison.Ordinal))
                {
                    return child;
                }
                foreach (var property in element.EnumerateObject()) { pending.Push(property.Value); }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray()) { pending.Push(item); }
            }
        }
        return null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Child read failed.")]
    private static partial void WarnChildReadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read screen '{Id}' to act on it.")]
    private static partial void WarnCouldNotReadScreen(ILogger logger, Exception exception, NeuronId id);
}
