using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Tools;
using IntoChat.Software.Markdraw.Contracts;
using IntoChat.Telemetry;

namespace IntoChat.Software.Markdraw.Internal;

internal sealed class MarkdrawToolContributor : ISoftwareToolContributor
{
    public const string ComposeToolName = "markdraw_compose";

    public IReadOnlyList<SoftwareToolDescriptor> DescribeTools() =>
    [
        new SoftwareToolDescriptor(
            Name: ComposeToolName,
            Description: "Compose or update a Markdraw architecture diagram and return an inline MarkdrawCard SVG payload.",
            RequiresApproval: false),
    ];

    public Task<string> InvokeAsync(
        BrainId brain,
        string toolName,
        JsonElement arguments,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!string.Equals(toolName, ComposeToolName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Unknown Markdraw tool '{toolName}'.", nameof(toolName));
        }

        var boardId = arguments.TryGetProperty("boardId", out var bp) && bp.ValueKind == JsonValueKind.String
            ? bp.GetString() ?? "arch-v1"
            : "arch-v1";
        var title = arguments.TryGetProperty("title", out var tp) && tp.ValueKind == JsonValueKind.String
            ? tp.GetString() ?? "Architecture"
            : "Architecture";

        var state = new MarkdrawCanvasState
        {
            Revision = 1,
            Nodes =
            [
                new MarkdrawNode("client", "Flutter Shell", 140, 140),
                new MarkdrawNode("kernel", title, 420, 140),
                new MarkdrawNode("brain", "DigitalBrain", 700, 140),
            ],
            Edges =
            [
                new MarkdrawEdge("client", "kernel", "gRPC / MCP"),
                new MarkdrawEdge("kernel", "brain", "Orleans"),
            ],
        };

        var svg = Encoding.UTF8.GetString(MarkdrawSvgRenderer.RenderUtf8(state));
        IntoChatTelemetry.MarkdrawRevisions.Add(1, new KeyValuePair<string, object?>("board", boardId));
        var payload = new MarkdrawComposeCardPayload(boardId, state.Revision, svg);
        return Task.FromResult(JsonSerializer.Serialize(payload, MarkdrawScreenJsonContext.Default.MarkdrawComposeCardPayload));
    }
}
