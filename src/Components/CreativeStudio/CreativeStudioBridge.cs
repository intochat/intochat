using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.Logging;

namespace IntoChat.CreativeStudio;

/// <summary>Result of resolving and opening an on-demand studio session.</summary>
public sealed record CreativeStudioOpenResult(
    string StudioId,
    string Mode,
    string Document,
    string WebUrl,
    string McpUri,
    WasmBundleStatus BundleStatus,
    string Status);

/// <summary>
/// Runtime bridge keeping <c>IntoChat.OS.Modules.ArtCraft</c> and egress I/O outside <c>Screens/</c>.
/// </summary>
public static class CreativeStudioBridge
{
    private static readonly ILogger Log = OsConsoleLog.For(typeof(CreativeStudioBridge));

    private static T? OptionalNeuron<T>(IBrain brain, INeuronContext context, string key) where T : class
    {
        try
        {
            var type = DefaultNeuronTypeAttribute.Of(typeof(T));
            return type is not null && context.ClassOf(type) is not null ? brain.Get<T>(key) : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    public static string ResolveTargetStudioId(string? requestedStudioId, string? requestedDocument, string currentStudioId)
    {
        if (!string.IsNullOrWhiteSpace(requestedStudioId)
            && CreativeStudioCatalog.TryGet(requestedStudioId, out var explicitStudio))
        {
            return explicitStudio.Id;
        }

        if (!string.IsNullOrWhiteSpace(requestedDocument)
            && CreativeStudioCatalog.FindByExtension(requestedDocument) is { } inferred)
        {
            return inferred.Id;
        }

        return CreativeStudioCatalog.TryGet(currentStudioId, out var current)
            ? current.Id
            : CreativeStudioCatalog.HubStudioId;
    }

    public static async Task<string> ResolvePreferredModeAsync(
        IBrain brain,
        INeuronContext context,
        string fallback = CreativeStudioModes.WasmUiMode)
    {
        try
        {
            if (OptionalNeuron<IUserSettings>(brain, context, "settings") is { } settings)
            {
                var state = await settings.Read().ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(state.ArtCraftDefaultMode))
                {
                    return CreativeStudioModes.Normalize(state.ArtCraftDefaultMode);
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "Falling back to {Fallback} execution mode for Creative Studio.", fallback);
        }

        return CreativeStudioModes.Normalize(fallback);
    }

    public static async Task<CreativeStudioOpenResult> OpenSessionAsync(
        IBrain brain,
        INeuronContext context,
        string studioId,
        string? requestedDocument,
        string? requestedMode,
        string currentMode,
        string currentDocument,
        string? cacheRoot = null,
        CancellationToken ct = default)
    {
        var descriptor = CreativeStudioCatalog.Get(studioId);
        var mode = CreativeStudioModes.Normalize(string.IsNullOrWhiteSpace(requestedMode) ? currentMode : requestedMode);
        var fallbackDoc = string.IsNullOrWhiteSpace(currentDocument) ? descriptor.DefaultDocument : currentDocument;
        var doc = string.IsNullOrWhiteSpace(requestedDocument) ? fallbackDoc : requestedDocument.Trim();
        doc = await ResolveWorkspaceDocumentAsync(brain, context, descriptor, doc, !string.IsNullOrWhiteSpace(requestedDocument)).ConfigureAwait(false);

        var webUrl = descriptor.StaticWebPath;
        var mcpUri = descriptor.McpEndpointUri;
        var connected = false;

        if (OptionalNeuron<IArtCraftStudio>(brain, context, IArtCraftStudio.StudioKey) is { } studio)
        {
            try
            {
                var session = await studio.Open(descriptor.Id, ct).ConfigureAwait(false);
                mcpUri = session.McpKey;
                webUrl = ResolveEmbeddedWebUrl(descriptor, session.WebUrl);
                connected = true;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "ArtCraft studio MCP endpoint is optional when opening {Studio} in local mode.", descriptor.Title);
            }
        }

        var bundleStatus = descriptor.GetBundleStatus(cacheRoot);
        var modeLabel = FormatModeLabel(descriptor, mode);
        var status = connected
            ? $"{descriptor.Title} tools connected ({modeLabel}) · Active: {doc}"
            : $"{descriptor.Title} studio ready ({modeLabel} · {bundleStatus}) · Active: {doc}";

        return new CreativeStudioOpenResult(descriptor.Id, mode, doc, webUrl, mcpUri, bundleStatus, status);
    }

    public static async Task<CreativeStudioCommandOutcome> ExecuteCommandAsync(
        IBrain brain,
        INeuronContext context,
        string studioId,
        string instructionOrCommand,
        string? explicitParamsJson,
        string targetDocument,
        string mode)
    {
        var descriptor = CreativeStudioCatalog.Get(studioId);
        var normalizedMode = CreativeStudioModes.Normalize(mode);
        if (OptionalNeuron<IArtCraftEngine>(brain, context, "apps/artcraft-engine") is not { } engine)
        {
            return new CreativeStudioCommandOutcome(
                descriptor.Id,
                normalizedMode,
                instructionOrCommand,
                descriptor.Title,
                targetDocument,
                string.Empty,
                $"The ArtCraft engine is not available to {descriptor.Title}.",
                string.Empty,
                [],
                IsValidCommand: false);
        }

        try
        {
            var result = await engine.Execute(descriptor.Id, instructionOrCommand, explicitParamsJson, targetDocument, normalizedMode).ConfigureAwait(false);
            return new CreativeStudioCommandOutcome(
                descriptor.Id,
                result.ExecutionMode,
                result.CommandId,
                result.CommandTitle,
                result.InputDocument,
                result.OutputDocument,
                result.Summary,
                result.PreviewDataUrl,
                result.LayersOrTracks,
                result.IsValidCommand);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogWarning(error, "The ArtCraft engine did not run {Studio} command {Command}.", descriptor.Title, instructionOrCommand);
            return new CreativeStudioCommandOutcome(
                descriptor.Id,
                normalizedMode,
                instructionOrCommand,
                descriptor.Title,
                targetDocument,
                string.Empty,
                $"The ArtCraft engine did not run '{instructionOrCommand}': {error.Message}",
                string.Empty,
                [],
                IsValidCommand: false);
        }
    }

    public static Task<WasmBundleInstallResult> EnsureWasmBundleAsync(
        string studioId,
        string? cacheRoot = null,
        IEgress? egress = null,
        CancellationToken ct = default)
        => ArtCraftWasmBundleManager.EnsureInstalledAsync(studioId, cacheRoot, egress, ct);

    public static string ResolveEmbeddedWebUrl(CreativeStudioDescriptor descriptor, string? candidateUrl)
    {
        if (string.IsNullOrWhiteSpace(candidateUrl)) { return descriptor.StaticWebPath; }
        var trimmed = candidateUrl.Trim();
        if (trimmed.StartsWith("http://localhost:180", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("http://127.0.0.1:180", StringComparison.OrdinalIgnoreCase))
        {
            return descriptor.StaticWebPath;
        }
        return trimmed;
    }

    public static string FormatModeLabel(CreativeStudioDescriptor descriptor, string mode)
        => CreativeStudioModes.Normalize(mode) == CreativeStudioModes.WasmUiMode
            ? "WASM Web UI"
            : $"MCP Server ({descriptor.Id}-mcp)";

    private static async Task<string> ResolveWorkspaceDocumentAsync(
        IBrain brain,
        INeuronContext context,
        CreativeStudioDescriptor descriptor,
        string doc,
        bool explicitly)
    {
        if (OptionalNeuron<IWorkspaceFiles>(brain, context, WorkspaceFilesDefaults.Key) is not { } files) { return doc; }
        try
        {
            if (await files.Find(doc).ConfigureAwait(false) is { IsFolder: false } found) { return found.Path; }
            if (explicitly || !string.Equals(doc, descriptor.DefaultDocument, StringComparison.OrdinalIgnoreCase)) { return doc; }
            var match = (await files.List("").ConfigureAwait(false)).FirstOrDefault(file => !file.IsFolder
                && descriptor.SupportedExtensions.Any(extension => file.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)));
            return match?.Path ?? doc;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "The workspace is optional when opening {Studio}.", descriptor.Title);
            return doc;
        }
    }
}
