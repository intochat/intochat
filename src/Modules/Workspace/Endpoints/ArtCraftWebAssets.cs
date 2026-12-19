using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.ArtCraft;

namespace IntoChat.OS.Modules.Apps;

internal static partial class ArtCraftWebAssets
{
    private static readonly ConcurrentDictionary<string, string> Templates = new(StringComparer.Ordinal);

    public static string Load(string fileName) => Templates.GetOrAdd(fileName, ReadEmbeddedAsset);

    private static string ReadEmbeddedAsset(string fileName)
    {
        var assembly = typeof(ArtCraftWebAssets).Assembly;
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase)
                || n.EndsWith("/" + fileName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(n, fileName, StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException($"Missing embedded ArtCraft asset '{fileName}'.");
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new FileNotFoundException($"Cannot open embedded ArtCraft asset '{name}'.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public static string RenderBridgeScript(ArtCraftAppDescriptor d, string? activeDocument, string? brain)
    {
        var doc = JsonSerializer.Serialize(string.IsNullOrWhiteSpace(activeDocument) ? d.DefaultDocument : activeDocument, WorkspaceJsonContext.Default.String);
        var brainJson = string.IsNullOrWhiteSpace(brain) ? "null" : "\"" + JavaScriptEncoder.Default.Encode(brain) + "\"";
        var appId = JsonSerializer.Serialize(d.Id, WorkspaceJsonContext.Default.String);
        var title = JsonSerializer.Serialize(d.Title, WorkspaceJsonContext.Default.String);
        var extsJson = JsonSerializer.Serialize(d.SupportedExtensions, WorkspaceJsonContext.Default.IReadOnlyListString);

        return Load("artcraft-vfs-bridge.js")
            .Replace("__APP_ID__", appId, StringComparison.Ordinal)
            .Replace("__TITLE__", title, StringComparison.Ordinal)
            .Replace("__SUPPORTED_EXTS__", extsJson, StringComparison.Ordinal)
            .Replace("__BRAIN__", brainJson, StringComparison.Ordinal)
            .Replace("__DOC__", doc, StringComparison.Ordinal);
    }

    public static string RenderInteractiveStudio(ArtCraftAppDescriptor d, string? activeDocument, string? brain, bool canInstall)
    {
        var title = WebUtility.HtmlEncode(d.Title);
        var doc = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(activeDocument) ? d.DefaultDocument : activeDocument);
        var unavailable = canInstall ? string.Empty : $"{title} v{WebUtility.HtmlEncode(d.WebReleaseVersion)} is not bundled on this server yet.";

        return Load("artcraft-interactive-studio.html")
            .Replace("__TITLE__", title, StringComparison.Ordinal)
            .Replace("__SUBTITLE__", WebUtility.HtmlEncode(d.Subtitle), StringComparison.Ordinal)
            .Replace("__DESCRIPTION__", WebUtility.HtmlEncode(d.Description), StringComparison.Ordinal)
            .Replace("__ACCENT__", WebUtility.HtmlEncode(d.AccentHex), StringComparison.Ordinal)
            .Replace("__APP_ID__", d.Id, StringComparison.Ordinal)
            .Replace("__DOC__", doc, StringComparison.Ordinal)
            .Replace("__OUT_DOC__", WebUtility.HtmlEncode(d.DefaultOutputDocument), StringComparison.Ordinal)
            .Replace("__CMD_ID__", WebUtility.HtmlEncode(d.DefaultCommandId), StringComparison.Ordinal)
            .Replace("__CLI_BIN__", WebUtility.HtmlEncode(d.CliBinary), StringComparison.Ordinal)
            .Replace("__PARAMS_JSON__", WebUtility.HtmlEncode(d.DefaultParametersJson), StringComparison.Ordinal)
            .Replace("__BRIDGE_SCRIPT__", RenderBridgeScript(d, activeDocument, brain), StringComparison.Ordinal)
            .Replace("__AUTO_BOOT__", canInstall ? "true" : "false", StringComparison.Ordinal)
            .Replace("__INSTALL_DISPLAY__", canInstall ? "inline-block" : "none", StringComparison.Ordinal)
            .Replace("__UNAVAILABLE__", unavailable, StringComparison.Ordinal);
    }

    public static string RenderHub(ArtCraftAppDescriptor hub, string? activeDocument, string? brain)
    {
        var cards = new StringBuilder();
        foreach (var app in ArtCraftCatalog.All)
        {
            if (string.Equals(app.Id, ArtCraftCatalog.HubId, StringComparison.OrdinalIgnoreCase)) { continue; }
            AppendHubCard(cards, app);
        }

        var routes = JsonSerializer.Serialize(
            ArtCraftCatalog.All
                .Where(static app => app.Id != ArtCraftCatalog.HubId)
                .SelectMany(static app => app.SupportedExtensions.Select(ext => (ext: ext.ToLowerInvariant(), app)))
                .GroupBy(static pair => pair.ext)
                .ToDictionary(static g => g.Key, static g => new ArtCraftRouteTargetWire(g.First().app.Id, g.First().app.Title)),
            WorkspaceJsonContext.Default.DictionaryStringArtCraftRouteTargetWire);

        return Load("artcraft-hub.html")
            .Replace("__BRIDGE_SCRIPT__", RenderBridgeScript(hub, activeDocument, brain), StringComparison.Ordinal)
            .Replace("__HUB_ID__", hub.Id, StringComparison.Ordinal)
            .Replace("__STUDIO_COUNT__", ArtCraftCatalog.All.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("__CARDS__", cards.ToString(), StringComparison.Ordinal)
            .Replace("__ROUTES__", routes, StringComparison.Ordinal);
    }

    private static void AppendHubCard(StringBuilder cards, ArtCraftAppDescriptor app)
    {
        var title = WebUtility.HtmlEncode(app.Title);
        var sub = WebUtility.HtmlEncode(app.Subtitle);
        var accent = WebUtility.HtmlEncode(app.AccentHex);
        var exts = WebUtility.HtmlEncode(string.Join(" ", app.SupportedExtensions.Take(4)));
        var badge = !string.IsNullOrWhiteSpace(app.WebReleaseVersion) ? $"WASM v{WebUtility.HtmlEncode(app.WebReleaseVersion)}" : "MCP / CLI";
        cards.Append($$"""
              <a href="/artcraft/{{app.Id}}/index.html" style="text-decoration:none;color:inherit;background:#161c2a;border:1px solid #242e42;border-top:3px solid {{accent}};border-radius:12px;padding:16px;display:flex;flex-direction:column;gap:6px;transition:transform 0.15s ease,border-color 0.15s ease">
                <div style="display:flex;justify-content:space-between;align-items:center">
                  <strong style="font-size:15px">{{title}}</strong>
                  <span style="font-size:11px;padding:2px 8px;border-radius:999px;background:rgba(255,255,255,0.06);color:{{accent}};font-weight:600">{{badge}}</span>
                </div>
                <div style="font-size:12.5px;color:#9aa7bd">{{sub}}</div>
                <div style="font-family:monospace;font-size:11px;color:#6f7d95;margin-top:auto">{{exts}}</div>
              </a>
            """);
    }

    public static string RenderSceneStudio(ArtCraftAppDescriptor d, string? activeDocument, string bridgeScript)
    {
        var doc = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(activeDocument) ? d.DefaultDocument : activeDocument);
        var accentJson = JsonSerializer.Serialize(d.AccentHex, WorkspaceJsonContext.Default.String);
        return Load("artcraft-scene-studio.html")
            .Replace("__TITLE__", WebUtility.HtmlEncode(d.Title), StringComparison.Ordinal)
            .Replace("__SUBTITLE__", WebUtility.HtmlEncode(d.Subtitle), StringComparison.Ordinal)
            .Replace("__ACCENT__", WebUtility.HtmlEncode(d.AccentHex), StringComparison.Ordinal)
            .Replace("__ACCENT_JSON__", accentJson, StringComparison.Ordinal)
            .Replace("__APP_ID__", d.Id, StringComparison.Ordinal)
            .Replace("__DOC__", doc, StringComparison.Ordinal)
            .Replace("__EXTENSIONS__", WebUtility.HtmlEncode(string.Join(" ", d.SupportedExtensions)), StringComparison.Ordinal)
            .Replace("__CLI__", WebUtility.HtmlEncode(d.CliBinary), StringComparison.Ordinal)
            .Replace("__BRIDGE_SCRIPT__", bridgeScript, StringComparison.Ordinal);
    }

    public static string IntoHead(string html, string markup)
    {
        if (markup.Length == 0) { return html; }
        var head = HeadTag().Match(html);
        if (head.Success) { return html.Insert(head.Index + head.Length, markup); }
        var root = HtmlTag().Match(html);
        var wrapped = "<head>" + markup + "\n</head>";
        return root.Success ? html.Insert(root.Index + root.Length, wrapped) : wrapped + html;
    }

    [GeneratedRegex(@"<head(?:\s[^>]*)?>", RegexOptions.IgnoreCase)]
    private static partial Regex HeadTag();

    [GeneratedRegex(@"<html(?:\s[^>]*)?>", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlTag();
}
