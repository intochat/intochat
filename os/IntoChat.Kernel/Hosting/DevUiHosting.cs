#if !INTOCHAT_OS_AOT
using IntoChat.Host.Configuration;
using IntoChat.Sdk.AI.Agents;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.DevUI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Agents.AI.Hosting.AGUI.AspNetCore;
using Microsoft.Extensions.AI;

namespace IntoChat.Kernel.Hosting;

internal static class DevUiHosting
{
    public const string EnabledKey = "IntoChatOS:DevUI:Enabled";
    public const string DefaultAgentId = ChatDefaults.DefaultAgentId;
    public const string AguiPath = "/agui/assistant";
    private const string AssistantChatClientKey = "intochat.assistant";

    public static bool IsEnabled(IHostEnvironment environment, IConfiguration configuration)
        => (environment.IsDevelopment()
            || string.Equals(configuration[IntoChatOSNames.TopologyKey], IntoChatOSNames.TopologyLocal, StringComparison.OrdinalIgnoreCase))
            && configuration.GetValue(EnabledKey, true);

    public static void AddDevUIForAssistant(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        // DevUI / AG-UI host endpoints require an AIAgent registration; TurnPipeline owns the inner
        // ChatClientAgent + OrleansChatHistoryProvider + ToolApprovalAgent execution loop, so this
        // boundary adapter disables outer history persistence to avoid double-history conflicts.
        _ = builder.AddAIAgent(DefaultAgentId, (services, name) =>
            new ChatClientAgent(
                services.GetRequiredKeyedService<IChatClient>(AssistantChatClientKey),
                new ChatClientAgentOptions
                {
                    Name = name,
                    Description = "IntoChat OS Assistant with live OS tools and Aspire dev MCP.",
                    ClearOnChatHistoryProviderConflict = true,
                    ChatHistoryProvider = null,
                }));
        _ = builder.Services.AddAGUIServer();

        if (!IsEnabled(builder.Environment, builder.Configuration))
        {
            return;
        }

        _ = builder.AddOpenAIResponses();
        _ = builder.AddOpenAIConversations();
        _ = builder.AddDevUI();
    }

    public static void MapDevUIForAssistant(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        _ = app.MapAGUIServer(DefaultAgentId, AguiPath);
        if (!IsEnabled(app.Environment, app.Configuration))
        {
            return;
        }

        _ = app.MapOpenAIResponses();
        _ = app.MapOpenAIConversations();
        _ = app.MapDevUI();
    }
}
#endif
