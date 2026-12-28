using System.Text;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI.Signals;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal.Tools;

internal sealed class OsCapabilityContextProvider(
    BrainId brain,
    AgentTurnAuthority authority,
    IGrainSignalSink? signalSink,
    IEnumerable<ISoftwareToolContributor> contributors,
    NeuronId? conversationSink = null,
    ISoftwareMcpToolProvider? mcpToolProvider = null,
    ILocalFolderLeaseBroker? leaseBroker = null) : AIContextProvider
{
    protected override async ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        if (!authority.IsOwnerTrusted)
        {
            return new AIContext();
        }

        var tools = new List<AITool>
        {
            new WindowOpenAIFunction(brain, signalSink, conversationSink, leaseBroker),
        };

        foreach (var contributor in contributors)
        {
            foreach (var desc in contributor.DescribeTools())
            {
                tools.Add(new ContributedSoftwareAIFunction(brain, contributor, desc));
            }
        }

        if (mcpToolProvider is not null)
        {
            foreach (var software in mcpToolProvider.ListMcpSoftware())
            {
                try
                {
                    var mcpTools = await mcpToolProvider.ListToolsAsync(software.Id, ct: cancellationToken);
                    foreach (var toolInfo in mcpTools)
                    {
                        tools.Add(new McpSoftwareAIFunction(mcpToolProvider, software.Id, toolInfo));
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                }
            }
        }

        return new AIContext { Tools = tools };
    }

    private sealed class WindowOpenAIFunction(
        BrainId brain,
        IGrainSignalSink? signalSink,
        NeuronId? conversationSink,
        ILocalFolderLeaseBroker? leaseBroker) : AIFunction
    {
        private static readonly JsonElement Schema = JsonDocument.Parse(
            """
            {
              "type": "object",
              "properties": {
                "appId": {
                  "type": "string",
                  "description": "IntoChat OS app ID (e.g. gridcraft, figcraft, settings, files, notes, tasks, devtools). Optional when documentPath is provided."
                },
                "documentPath": {
                  "type": "string",
                  "description": "Optional local or leased file path to open in the associated IntoChat app (e.g. C:\\Users\\...\\Book1.xlsx)."
                }
              }
            }
            """).RootElement.Clone();

        public override string Name => "window_open";
        public override string Description => "Open a native IntoChat OS application window or open a local/leased file (such as .xlsx in GridCraft or .figcraft in FigCraft).";
        public override JsonElement JsonSchema => Schema;

        protected override async ValueTask<object?> InvokeCoreAsync(
            AIFunctionArguments arguments,
            CancellationToken cancellationToken)
        {
            var appId = arguments.TryGetValue("appId", out var a) ? a?.ToString()?.Trim() : null;
            var docPath = arguments.TryGetValue("documentPath", out var d) ? d?.ToString()?.Trim()
                : arguments.TryGetValue("path", out var p) ? p?.ToString()?.Trim()
                : null;

            FileAssociation? assoc = null;
            if (string.IsNullOrWhiteSpace(appId) && !string.IsNullOrWhiteSpace(docPath))
            {
                assoc = FileAssociationCatalog.Resolve(docPath);
                appId = assoc.AppId;
            }

            if (string.IsNullOrWhiteSpace(appId))
            {
                return "Missing required parameter 'appId' or 'documentPath'.";
            }

            assoc ??= !string.IsNullOrWhiteSpace(docPath) ? FileAssociationCatalog.Resolve(docPath) : null;
            string? needsLeaseFolder = null;
            if (!string.IsNullOrWhiteSpace(docPath) && Path.IsPathRooted(docPath))
            {
                if (!File.Exists(docPath))
                {
                    using var errMs = new MemoryStream();
                    using (var errWriter = new Utf8JsonWriter(errMs))
                    {
                        errWriter.WriteStartObject();
                        errWriter.WriteString("kind", "window_open_error");
                        errWriter.WriteString("error", "file_not_found");
                        errWriter.WriteString("path", docPath);
                        errWriter.WriteEndObject();
                    }

                    return Encoding.UTF8.GetString(errMs.ToArray());
                }

                if (leaseBroker is not null)
                {
                    try
                    {
                        _ = await leaseBroker.AuthorizePathAsync(brain, null, docPath, writeAccess: false, cancellationToken);
                    }
                    catch (ConfinementDenied)
                    {
                        needsLeaseFolder = Path.GetDirectoryName(Path.GetFullPath(docPath)) ?? docPath;
                    }
                }
            }

            var signal = new WindowOpenRequested(appId, docPath, PopOut: true);

            if (signalSink is not null)
            {
                await signalSink.PublishAsync(
                    new NeuronId(brain, IAiAsk.TypeName, ChatDefaults.DefaultAgentId),
                    signal,
                    ephemeral: true,
                    cancellationToken);

                if (conversationSink is { } convTarget)
                {
                    await signalSink.PublishAsync(
                        convTarget,
                        signal,
                        ephemeral: true,
                        cancellationToken);
                }
            }

            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteString("kind", needsLeaseFolder is not null ? "window_open_needs_lease" : "window_open");
                writer.WriteString("appId", appId);
                if (!string.IsNullOrWhiteSpace(docPath))
                {
                    writer.WriteString("documentPath", docPath);
                    writer.WriteString("path", docPath);
                    writer.WriteString("fileName", Path.GetFileName(docPath));
                }

                if (needsLeaseFolder is not null)
                {
                    writer.WriteString("folder", needsLeaseFolder);
                    writer.WriteString("message", $"Opened {appId}; folder '{needsLeaseFolder}' requires one-click owner access approval in the window before the file loads.");
                }

                if (assoc is not null)
                {
                    writer.WriteString("brandAsset", assoc.IconAsset);
                }

                writer.WriteEndObject();
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        }
    }

    private sealed class ContributedSoftwareAIFunction(
        BrainId brain,
        ISoftwareToolContributor contributor,
        SoftwareToolDescriptor descriptor) : AIFunction
    {
        private static readonly JsonElement DefaultSchema =
            JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement.Clone();

        private readonly JsonElement _schema = ParseSchema(descriptor.ParametersSchemaJson);

        public override string Name => descriptor.Name;
        public override string Description => descriptor.Description;
        public override JsonElement JsonSchema => _schema;

        protected override async ValueTask<object?> InvokeCoreAsync(
            AIFunctionArguments arguments,
            CancellationToken cancellationToken)
        {
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                foreach (var (k, v) in arguments)
                {
                    if (v is JsonElement el)
                    {
                        writer.WritePropertyName(k);
                        el.WriteTo(writer);
                    }
                    else
                    {
                        writer.WriteString(k, v?.ToString() ?? string.Empty);
                    }
                }

                writer.WriteEndObject();
            }

            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(ms.ToArray()));
            return await contributor.InvokeAsync(brain, descriptor.Name, doc.RootElement, cancellationToken);
        }

        private static JsonElement ParseSchema(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return DefaultSchema;
            }

            try
            {
                using var doc = JsonDocument.Parse(raw);
                return doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                return DefaultSchema;
            }
        }
    }

    private sealed class McpSoftwareAIFunction(
        ISoftwareMcpToolProvider provider,
        SoftwareId softwareId,
        SoftwareMcpToolInfo info) : AIFunction
    {
        private static readonly JsonElement DefaultSchema =
            JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement.Clone();

        private readonly JsonElement _schema = ParseSchema(info.InputSchemaJson);

        public override string Name => info.Name;
        public override string Description => info.Description;
        public override JsonElement JsonSchema => _schema;

        protected override async ValueTask<object?> InvokeCoreAsync(
            AIFunctionArguments arguments,
            CancellationToken cancellationToken)
        {
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                foreach (var (k, v) in arguments)
                {
                    if (v is JsonElement el)
                    {
                        writer.WritePropertyName(k);
                        el.WriteTo(writer);
                    }
                    else
                    {
                        writer.WriteString(k, v?.ToString() ?? string.Empty);
                    }
                }

                writer.WriteEndObject();
            }

            var result = await provider.InvokeToolAsync(
                softwareId,
                info.Name,
                Encoding.UTF8.GetString(ms.ToArray()),
                ct: cancellationToken);
            return result.Succeeded ? result.Content : $"Error: {result.Error ?? result.Content}";
        }

        private static JsonElement ParseSchema(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return DefaultSchema;
            }

            try
            {
                using var doc = JsonDocument.Parse(raw);
                return doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                return DefaultSchema;
            }
        }
    }
}
