using IntoChat.Sdk.UI.Host.Views;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Sdk.UI.Views;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Screens;

internal static class ScreenTreeHelpers
{
    internal static readonly JsonElement EmptyObject = ParseElement("{}");

    internal static JsonElement ParseElement(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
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

    public static string FormatTitle(string appId) => ScreenApprovalExtractor.FormatTitle(appId);

    private static bool HasObject(JsonElement node, string name)
        => node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object;
}
