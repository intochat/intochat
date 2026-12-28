using System.Text;
using System.Text.Json;
using ArtCraft.Software.Suite.Contracts;
using IntoChat.Sdk.Tools;

namespace ArtCraft.Software.Suite.Internal;

internal sealed class ArtCraftLiveToolContributor(StudioBridgeHub hub) : ISoftwareToolContributor
{
    public const string InspectTool = "artcraft_inspect";
    public const string CommandsTool = "artcraft_commands";
    public const string ExecuteTool = "artcraft_execute";
    public const string SaveTool = "artcraft_save";
    public const string ScreenshotTool = "artcraft_screenshot";

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    public IReadOnlyList<SoftwareToolDescriptor> DescribeTools() =>
    [
        new SoftwareToolDescriptor(
            Name: InspectTool,
            Description: "Inspect the live open ArtCraft studio document (e.g. GridCraft sheets, used ranges, formulas, cells, selection) in real time.",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{"studio":{"type":"string","description":"Studio ID (e.g. gridcraft, figcraft, wordcraft, deckcraft, photocraft)"}},"required":["studio"]}"""),
        new SoftwareToolDescriptor(
            Name: CommandsTool,
            Description: "List available live commands supported by an open ArtCraft studio (e.g. cell.set, sheet.insert, file.save).",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{"studio":{"type":"string","description":"Studio ID (e.g. gridcraft, figcraft)"}},"required":["studio"]}"""),
        new SoftwareToolDescriptor(
            Name: ExecuteTool,
            Description: "Execute a live command inside an open ArtCraft studio window (e.g. command='cell.set', params={\"cell\":\"B13\",\"input\":\"=SUM(B2:B12)\"}) so the user sees changes happen live.",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{"studio":{"type":"string","description":"Studio ID (e.g. gridcraft, figcraft)"},"command":{"type":"string","description":"Command name from artcraft_commands (e.g. cell.set, sheet.insert)"},"params":{"type":"object","description":"Command parameters object"}},"required":["studio","command"]}"""),
        new SoftwareToolDescriptor(
            Name: SaveTool,
            Description: "Save the currently open ArtCraft studio document to disk (updating the open file, or saving as a new file when saveAsPath is provided) with atomic write and FastCDC rollback.",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{"studio":{"type":"string","description":"Studio ID (e.g. gridcraft, figcraft)"},"saveAsPath":{"type":"string","description":"Optional new file path to Save As a new file (omit to update the currently open file)"}},"required":["studio"]}"""),
        new SoftwareToolDescriptor(
            Name: ScreenshotTool,
            Description: "Capture a live PNG screenshot (base64) of an open ArtCraft studio viewport to visually inspect changes.",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{"studio":{"type":"string","description":"Studio ID (e.g. gridcraft, figcraft)"}},"required":["studio"]}"""),
    ];

    public async Task<string> InvokeAsync(
        BrainId brain,
        string toolName,
        JsonElement arguments,
        CancellationToken ct = default)
    {
        var studio = arguments.TryGetProperty("studio", out var sProp) ? sProp.GetString()?.Trim().ToLowerInvariant() : null;
        if (string.IsNullOrWhiteSpace(studio) || ArtCraftCatalog.Find(studio) is not { } desc)
        {
            throw new ArgumentException("Parameter 'studio' must be a valid ArtCraft studio ID (e.g. gridcraft, figcraft).");
        }

        if (string.Equals(toolName, InspectTool, StringComparison.OrdinalIgnoreCase))
        {
            return await hub.InvokeRequestAsync(brain, desc.Id, "docInspect", "{}", DefaultTimeout, ct).ConfigureAwait(false);
        }

        if (string.Equals(toolName, CommandsTool, StringComparison.OrdinalIgnoreCase))
        {
            return await hub.InvokeRequestAsync(brain, desc.Id, "commands", "{}", DefaultTimeout, ct).ConfigureAwait(false);
        }

        if (string.Equals(toolName, ScreenshotTool, StringComparison.OrdinalIgnoreCase))
        {
            return await hub.InvokeRequestAsync(brain, desc.Id, "screenshot", "{}", DefaultTimeout, ct).ConfigureAwait(false);
        }

        if (string.Equals(toolName, ExecuteTool, StringComparison.OrdinalIgnoreCase))
        {
            var command = arguments.TryGetProperty("command", out var cmdProp) ? cmdProp.GetString()?.Trim() : null;
            if (string.IsNullOrWhiteSpace(command))
            {
                throw new ArgumentException("Parameter 'command' is required.");
            }

            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteString("command", command);
                writer.WritePropertyName("params");
                if (arguments.TryGetProperty("params", out var pProp) && pProp.ValueKind == JsonValueKind.Object)
                {
                    pProp.WriteTo(writer);
                }
                else
                {
                    writer.WriteStartObject();
                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
            }

            return await hub.InvokeRequestAsync(brain, desc.Id, "execute", Encoding.UTF8.GetString(ms.ToArray()), DefaultTimeout, ct).ConfigureAwait(false);
        }

        if (string.Equals(toolName, SaveTool, StringComparison.OrdinalIgnoreCase))
        {
            var saveAsPath = arguments.TryGetProperty("saveAsPath", out var sp) ? sp.GetString()?.Trim() : null;
            var saved = await hub.SaveActiveDocumentAsync(brain, desc.Id, saveAsPath, DefaultTimeout, ct).ConfigureAwait(false);
            var response = new ArtCraftLeasedSaveResponse(
                saved.Succeeded,
                saved.SaveId ?? string.Empty,
                saved.StudioId,
                saved.FilePath,
                saved.BytesWritten,
                saved.Revision,
                saved.RollbackCid);
            return JsonSerializer.Serialize(response, ArtCraftBridgeJsonContext.Default.ArtCraftLeasedSaveResponse);
        }

        throw new ArgumentException($"Unknown ArtCraft live tool '{toolName}'.", nameof(toolName));
    }
}
