using System.Text;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal.Tools;

internal sealed class OsCapabilityContextProvider(
    BrainId brain,
    AgentTurnAuthority authority,
    IGrainSignalSink? signalSink,
    IEnumerable<ISoftwareToolContributor> contributors) : AIContextProvider
{
    protected override ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        if (!authority.IsOwnerTrusted)
        {
            return ValueTask.FromResult(new AIContext());
        }

        var tools = new List<AITool>
        {
            new WindowOpenAIFunction(brain, signalSink),
        };

        foreach (var contributor in contributors)
        {
            foreach (var desc in contributor.DescribeTools())
            {
                tools.Add(new ContributedSoftwareAIFunction(brain, contributor, desc));
            }
        }

        return ValueTask.FromResult(new AIContext { Tools = tools });
    }

    private sealed class WindowOpenAIFunction(BrainId brain, IGrainSignalSink? signalSink) : AIFunction
    {
        public override string Name => "window_open";
        public override string Description => "Open a native IntoChat OS application window (e.g., gridcraft, settings, files).";

        protected override async ValueTask<object?> InvokeCoreAsync(
            AIFunctionArguments arguments,
            CancellationToken cancellationToken)
        {
            var appId = arguments.TryGetValue("appId", out var a) ? a?.ToString() : null;
            var docPath = arguments.TryGetValue("documentPath", out var d) ? d?.ToString() : null;
            if (string.IsNullOrWhiteSpace(appId))
            {
                return "Missing required parameter 'appId'.";
            }

            if (signalSink is not null)
            {
                await signalSink.PublishAsync(
                    new NeuronId(brain, IAiAsk.TypeName, "ino"),
                    new WindowOpenRequested(appId.Trim(), docPath, PopOut: true),
                    ephemeral: true,
                    cancellationToken);
            }

            return $"Opened window '{appId.Trim()}'.";
        }
    }

    private sealed class ContributedSoftwareAIFunction(
        BrainId brain,
        ISoftwareToolContributor contributor,
        SoftwareToolDescriptor descriptor) : AIFunction
    {
        public override string Name => descriptor.Name;
        public override string Description => descriptor.Description;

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
    }
}
