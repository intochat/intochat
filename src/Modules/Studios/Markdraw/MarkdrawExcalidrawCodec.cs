using System.Globalization;
using System.Security;
using System.Text;
using System.Text.Json;
using IntoChat.Features.Studios.Shared;

namespace IntoChat.Markdraw;

internal static class MarkdrawExcalidrawCodec
{
    public static string RenderExcalidrawJson(IReadOnlyList<MarkdrawElementSummary> elements)
    {
        var items = elements
            .Select(static e => new ExcalidrawElementDto(
                Id: e.Id,
                Type: e.Kind switch { "rect" => "rectangle", "FromId" => "arrow", _ => e.Kind },
                X: e.X,
                Y: e.Y,
                Width: e.Width,
                Height: e.Height,
                StrokeColor: e.Color ?? "#10b981",
                BackgroundColor: "#1e293b",
                Text: e.Label,
                FromId: e.FromId,
                ToId: e.ToId))
            .ToArray();

        var doc = new ExcalidrawDocumentDto(
            Type: "excalidraw",
            Version: 2,
            Source: "neuron://local/apps/markdraw",
            Elements: items,
            AppState: new ExcalidrawAppStateDto("#0f172a", 20));

        return JsonSerializer.Serialize(doc, StudiosJsonContext.Default.ExcalidrawDocumentDto);
    }

    public static MarkdrawElementSummary[] ParseExcalidrawJsonElements(string json)
    {
        try
        {
            var doc = JsonSerializer.Deserialize(json, StudiosJsonContext.Default.ExcalidrawDocumentDto);
            if (doc?.Elements is not { Length: > 0 } arr) { return []; }
            return [.. arr.Select(MapExcalidrawElement)];
        }
        catch (JsonException) { return []; }
    }

    private static MarkdrawElementSummary MapExcalidrawElement(ExcalidrawElementDto item, int index)
    {
        var id = string.IsNullOrWhiteSpace(item.Id) ? $"el-{index + 1}" : item.Id;
        var type = string.IsNullOrWhiteSpace(item.Type) ? "rect" : item.Type;
        var label = string.IsNullOrWhiteSpace(item.Text) ? id : item.Text;
        return new MarkdrawElementSummary(
            id, type == "rectangle" ? "rect" : type, label,
            item.X == 0 ? 100 : item.X, item.Y == 0 ? 100 : item.Y,
            item.Width == 0 ? 180 : item.Width, item.Height == 0 ? 80 : item.Height,
            item.FromId, item.ToId, item.StrokeColor ?? "#10b981");
    }

    public static string RenderSvgPreview(IReadOnlyList<MarkdrawElementSummary> elements)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 960 540\" width=\"960\" height=\"540\">");
        sb.AppendLine("  <rect width=\"960\" height=\"540\" fill=\"#0f172a\" rx=\"12\" />");
        var byId = elements.Where(e => e.Kind is not ("arrow" or "line")).ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var el in elements)
        {
            var stroke = string.IsNullOrWhiteSpace(el.Color) ? "#10b981" : el.Color;
            if (el.Kind is "arrow" or "line")
            {
                AppendConnectorSvg(sb, el, byId, stroke);
                continue;
            }

            sb.AppendLine(CultureInfo.InvariantCulture, $"  <rect x=\"{el.X}\" y=\"{el.Y}\" width=\"{el.Width}\" height=\"{el.Height}\" rx=\"8\" fill=\"#1e293b\" stroke=\"{stroke}\" stroke-width=\"2\" />");
            var safeLabel = SecurityElement.Escape(el.Label) ?? el.Id;
            sb.AppendLine(CultureInfo.InvariantCulture, $"  <text x=\"{el.X + 12}\" y=\"{el.Y + el.Height / 2 + 5}\" fill=\"#f8fafc\" font-family=\"Inter, sans-serif\" font-size=\"13\">{safeLabel}</text>");
        }

        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    private static void AppendConnectorSvg(
        StringBuilder sb,
        MarkdrawElementSummary el,
        Dictionary<string, MarkdrawElementSummary> byId,
        string stroke)
    {
        if (string.IsNullOrWhiteSpace(el.FromId)
            || string.IsNullOrWhiteSpace(el.ToId)
            || !byId.TryGetValue(el.FromId, out var fromEl)
            || !byId.TryGetValue(el.ToId, out var toEl))
        {
            return;
        }

        var (x1, y1) = (fromEl.X + fromEl.Width / 2, fromEl.Y + fromEl.Height / 2);
        var (x2, y2) = (toEl.X + toEl.Width / 2, toEl.Y + toEl.Height / 2);
        sb.AppendLine(CultureInfo.InvariantCulture, $"  <line x1=\"{x1}\" y1=\"{y1}\" x2=\"{x2}\" y2=\"{y2}\" stroke=\"{stroke}\" stroke-width=\"2.5\" />");
    }
}
