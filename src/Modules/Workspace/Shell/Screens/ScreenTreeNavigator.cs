using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.State;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Flutter.Views;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Flutter.Screens;

internal sealed partial class ScreenTreeNavigator(
    Func<NeuronId, IScreen> resolveScreen,
    Func<string, IApprovals> resolveApprovals,
    Func<string, IConfirmationInbox> resolveInbox,
    IScreenTargetResolver? targetResolver,
    ILogger? log)
{
    private const int MaxChildDepth = 4;
    internal static readonly JsonElement EmptyObject = ParseElement("{}");

    public async Task<JsonElement> InlineChildrenAsync(JsonElement view)
    {
        if (!view.GetRawText().Contains("\"" + NeuronRef.ChildKind + "\"", StringComparison.Ordinal)) { return view; }
        var root = JsonNode.Parse(view.GetRawText());
        if (root is null) { return view; }
        await InlineAsync(root, "", 0);
        return ParseElement(root.ToJsonString());
    }

    public async Task<(NeuronId Id, PublishedView View)?> TopScreenAsync(
        string brainId, string appId, string normalizedApp, string kind, CancellationToken ct = default)
    {
        if (!BrainId.IsValid(brainId)) { return null; }
        foreach (var id in await ScreenViewResolver.ScreenCandidatesAsync(new BrainId(brainId), appId, normalizedApp, kind, targetResolver, ct))
        {
            try
            {
                if (await resolveScreen(id).Read() is { } view) { return (id, view); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (log is not null) { WarnCouldNotReadScreen(log, ex, id); }
            }
        }
        return null;
    }

    public async Task<(string Path, PublishedView View, string Key)> NodeViewAsync(NeuronId screen, PublishedView top, string key)
    {
        var path = "";
        var view = top;
        var rest = key;
        for (var depth = 0; depth < MaxChildDepth && rest.IndexOf('/', StringComparison.Ordinal) is var slash and > 0; depth++)
        {
            var segment = rest[..slash];
            if (FindChild(view.View, segment) is null) { break; }
            path = path.Length == 0 ? segment : path + "/" + segment;
            view = await resolveScreen(screen).ReadChild(path) ?? throw new ActivationRefusedException(ActivationRefusedException.UnknownChild);
            rest = rest[(slash + 1)..];
        }
        return (path, view, rest);
    }

    public static string Through(string path, Command command)
    {
        if (path.Length == 0) { return command.Target; }
        if (ViewValidation.ToSelf(command)) { return path; }
        return path + "/" + (command.Target.StartsWith("./", StringComparison.Ordinal) ? command.Target[2..] : command.Target);
    }

    public static bool IsIntent(JsonElement node)
        => !HasObject(node, "command") && !HasObject(node, "onSubmit") && !HasObject(node, "close")
            && (HasObject(node, "intent") || (node.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String && kind.GetString() == "intent"));

    public static ScreenNodeItem[] ExtractNodes(JsonElement? root) => ScreenApprovalExtractor.ExtractNodes(root);

    public Task<ScreenApprovalItem[]> ExtractApprovalsAsync(string brain, string appId, JsonElement? root)
        => ScreenApprovalExtractor.ExtractApprovalsAsync(resolveApprovals, resolveInbox, log, brain, appId, root);

    public static string FormatTitle(string appId) => ScreenApprovalExtractor.FormatTitle(appId);

    private static JsonElement ParseElement(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private async Task InlineAsync(JsonNode node, string prefix, int depth)
    {
        if (node is JsonArray array)
        {
            foreach (var item in array.ToArray()) { if (item is not null) { await InlineAsync(item, prefix, depth); } }
            return;
        }
        if (node is not JsonObject obj) { return; }
        if (ChildOf(obj) is { } child) { await TryReplaceChildNodeAsync(obj, child, prefix, depth); return; }

        foreach (var (name, value) in obj.ToArray())
        {
            if (value is not null && name is not ("command" or "args" or "intent" or "resolve" or "onSubmit" or "props"))
            {
                await InlineAsync(value, prefix, depth);
            }
        }
    }

    private async Task TryReplaceChildNodeAsync(JsonObject obj, (string Key, NeuronId Id) child, string prefix, int depth)
    {
        try
        {
            if (await resolveScreen(child.Id).Read() is not { } childView || !childView.View.TryGetProperty("root", out var childRoot)) { return; }
            var path = prefix + child.Key + "/";
            var inlined = JsonNode.Parse(childRoot.GetRawText())!.AsObject();
            PrefixKeys(inlined, path);
            if (depth + 1 < MaxChildDepth) { await InlineAsync(inlined, path, depth + 1); }
            if (obj["props"] is { } childProps) { inlined["props"] = childProps.DeepClone(); }
            obj.Clear();
            foreach (var (name, value) in inlined.ToArray()) { inlined.Remove(name); obj[name] = value; }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (log is not null) { WarnChildReadFailed(log, ex); }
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
            if (value is not null && name is not ("command" or "args" or "intent" or "resolve" or "onSubmit" or "props")) { PrefixKeys(value, path); }
        }
    }

    private static (string Key, NeuronId Id)? ChildOf(JsonObject obj)
        => obj["kind"]?.GetValueKind() == JsonValueKind.String && (string?)obj["kind"] == "neuronRef"
            && obj["refKind"]?.GetValueKind() == JsonValueKind.String && (string?)obj["refKind"] == NeuronRef.ChildKind
            && obj["neuronUri"]?.GetValueKind() == JsonValueKind.String && NeuronId.TryParse((string?)obj["neuronUri"], out var id)
            && id.Key.LastIndexOf('/') is var slash and > 0
                ? (id.Key[(slash + 1)..], id)
                : null;

    private static bool HasObject(JsonElement node, string name) => node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object;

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
