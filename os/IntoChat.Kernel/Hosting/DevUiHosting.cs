#if !INTOCHAT_OS_AOT
using System.Runtime.CompilerServices;
using IntoChat.Host.Configuration;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Identity.Access;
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

    public static bool IsEnabled(IHostEnvironment environment, IConfiguration configuration)
        => (environment.IsDevelopment()
            || string.Equals(configuration[IntoChatOSNames.TopologyKey], IntoChatOSNames.TopologyLocal, StringComparison.OrdinalIgnoreCase))
            && configuration.GetValue(EnabledKey, true);

    public static void AddDevUIForAssistant(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _ = builder.AddAIAgent(DefaultAgentId, (services, name) =>
            new ChatClientAgent(
                new AssistantDevUiChatClient(services),
                name: name,
                description: "IntoChat OS Assistant with live OS tools and Aspire dev MCP."));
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

    private sealed class AssistantDevUiChatClient(IServiceProvider services) : IChatClient
    {
        public ChatClientMetadata Metadata { get; } = new("IntoChat.Assistant");

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var prompt = messages.LastOrDefault(static m => m.Role == ChatRole.User)?.Text ?? string.Empty;
            var caller = services.GetService<ICallerAmbient>()?.Current;
            var brain = caller?.Brain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId);
            var proxies = services.GetRequiredService<INeuronProxies>();
            var ask = proxies.Get<IAiAsk>(new NeuronId(brain, IAiAsk.TypeName, $"{DefaultAgentId}:devui"));
            var result = await ask.AskAsync(string.Empty, prompt, ct: cancellationToken);
            var text = string.IsNullOrWhiteSpace(result.Error) ? result.Text : $"Error: {result.Error}";
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { ModelId = result.ModelId };
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var response = await GetResponseAsync(messages, options, cancellationToken);
            yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text) { ModelId = response.ModelId };
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose()
        {
        }
    }
}
#endif
