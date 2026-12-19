using System.Globalization;
using System.Text;
using DigitalBrain.Contracts;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Logging;

namespace IntoChat.Markdraw.Screens;

public sealed partial class MarkdrawApp
{
    private IWorkspaceFiles? WorkspaceFiles
    {
        get
        {
            var type = DefaultNeuronTypeAttribute.Of(typeof(IWorkspaceFiles));
            return type is not null && Context.ClassOf(type) is not null ? Brain.Get<IWorkspaceFiles>(WorkspaceFilesDefaults.Key) : null;
        }
    }

    private string ResolveTargetDoc(string? requestedDoc) =>
        string.IsNullOrWhiteSpace(requestedDoc)
            ? (string.IsNullOrWhiteSpace(State.ActiveDocument) ? "/work/architecture.markdraw" : State.ActiveDocument)
            : NormalizeDocumentPath(requestedDoc);

    private static string SelectTemplateContent(string template, string targetDoc) =>
        template.Trim().ToLowerInvariant() is "pipeline" or "crm" or "sales" || targetDoc.Contains("pipeline", StringComparison.OrdinalIgnoreCase)
            ? DefaultPipelineScene
            : DefaultArchitectureScene;

    private static string UnescapeIncomingScene(string content)
    {
        if (!content.StartsWith('"') || !content.EndsWith('"') || content.Length < 2)
        {
            return content;
        }
        return UnescapeJsonStringSpan(content.AsSpan(1, content.Length - 2));
    }

    private static string UnescapeJsonStringSpan(ReadOnlySpan<char> source)
    {
        var sb = new StringBuilder(source.Length);
        for (var i = 0; i < source.Length; i++)
        {
            var ch = source[i];
            if (ch != '\\' || i + 1 >= source.Length) { sb.Append(ch); continue; }
            var next = source[++i];
            if (next == 'u' && i + 4 < source.Length && int.TryParse(source.Slice(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
            {
                sb.Append((char)code);
                i += 4;
                continue;
            }
            sb.Append(next switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', '"' => '"', '\\' => '\\', '/' => '/', _ => next });
        }
        return sb.ToString();
    }

    private static string NormalizeSceneFormat(string? requestedFormat, string docPath, string content)
    {
        var clean = requestedFormat?.Trim().ToLowerInvariant();
        return clean is "markdraw" or "excalidraw" ? clean : InferFormat(docPath, content);
    }

    private static string InferFormat(string docPath, string content) =>
        docPath.EndsWith(".excalidraw", StringComparison.OrdinalIgnoreCase) || content.TrimStart().StartsWith('{') ? "excalidraw" : "markdraw";

    public static string NormalizeDocumentPath(string raw)
        => MarkdrawSceneEngine.StoredPath(raw, "/work/architecture.markdraw", ".markdraw");

    private static string NormalizeExportPath(string raw, string defaultFormat)
        => MarkdrawSceneEngine.StoredPath(raw, $"/work/architecture.{defaultFormat}", $".{defaultFormat}");

    private string[] Drawn(string path) => [.. State.WorkspaceDrawings.Append(path).Distinct(StringComparer.OrdinalIgnoreCase)];

    private async Task<string?> ReadFromWorkspaceAsync(string path)
    {
        if (WorkspaceFiles is not { } files) { return null; }
        try { return await files.Read(path) is { } bytes ? Encoding.UTF8.GetString(bytes) : null; }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnReadingDrawing(_logger, error);
            return null;
        }
    }

    private async Task<string?> WriteToWorkspaceAsync(string path, string text)
    {
        if (WorkspaceFiles is not { } files) { return "this screen has no workspace."; }
        try { _ = await files.Write(path, Encoding.UTF8.GetBytes(text)); return null; }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnWritingDrawing(_logger, error);
            return error.Message;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Selecting canvas child element skipped.")]
    private static partial void WarnSelectingCanvasElement(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading live control.canvas snapshot skipped.")]
    private static partial void WarnReadingLiveCanvas(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading a drawing from the workspace failed.")]
    private static partial void WarnReadingDrawing(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Writing a drawing to the workspace failed.")]
    private static partial void WarnWritingDrawing(ILogger logger, Exception exception);
}
