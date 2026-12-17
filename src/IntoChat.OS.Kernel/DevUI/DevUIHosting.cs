using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Signals.Watch;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.DevUI;
using Microsoft.Agents.AI.Hosting.AGUI.AspNetCore;
using Microsoft.Agents.AI.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.DevUI;

public static class DevUIHosting
{
    public const string EnabledKey = "IntoChatOS:DevUI:Enabled";
    public const string Path = "/devui";
    public const string InoAgent = "ino";

    public static bool IsEnabled(IHostApplicationBuilder builder)
        => IsEnabled(builder.Environment, builder.Configuration);

    private static bool IsEnabled(IHostEnvironment environment, IConfiguration configuration)
        => (environment.IsDevelopment() || string.Equals(configuration["IntoChatOS:Topology"], "local", StringComparison.OrdinalIgnoreCase))
            && configuration.GetValue(EnabledKey, true);

    public const string AguiPath = "/agui/ino";

    public static void AddDevUIForIno(this IHostApplicationBuilder builder)
    {
        builder.AddAIAgent(InoAgent, (services, name) =>
        {
            var logger = services.GetService<ILoggerFactory>()?.CreateLogger(typeof(DevUIHosting));
            return new ChatClientAgent(
                ConversationChatClient.PerTurn(_ => CurrentConversation(services, logger)),
                name: name,
                description: "Your current Ino conversation (the same one the shell shows).");
        });
        builder.Services.AddAGUIServer();
        if (!IsEnabled(builder)) { return; }
        builder.Services.AddSingleton(new IntoChat.OS.Modules.AI.Workflows.WorkflowDefinition(ApprovalDemoWorkflow.Name,
            "Shouts its input and waits for a person to approve before it finishes.", ApprovalDemoWorkflow.Build));
        builder.AddWorkflow(ApprovalDemoWorkflow.Name, (_, _) => ApprovalDemoWorkflow.Build());
        builder.AddOpenAIResponses();
        builder.AddOpenAIConversations();
        builder.AddDevUI();
    }

    internal static async Task<(IConversation Conversation, ISignalWatch Watch)> CurrentConversation(IServiceProvider services, ILogger? logger = null)
    {
        var log = logger ?? services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DevUIHosting));
        var caller = services.GetService<ICallerAmbient>()?.Current ?? throw new UnauthorizedAccessException("The request carries no caller.");
        var key = await ConversationKey(caller.Brain, SiloNeurons.Get<IThreadDirectory>(services, new NeuronId(caller.Brain, Threads.Type, IThreadDirectory.DefaultKey)));
        log.LogInformation("DevUI turn for conversation {Conversation} (caller brain {Brain}).", key, caller.Brain.Value);
        return (SiloNeurons.Get<IConversation>(services, key), services.GetRequiredService<IIntoChatOSBrains>().Open(caller.Brain.Value));
    }

    internal static async Task<NeuronId> ConversationKey(BrainId brain, IThreadDirectory threads)
    {
        var activeId = ResolveActiveConversationId(await threads.Current());
        return new NeuronId(brain, IConversation.Type, IConversation.KeyOf(activeId));
    }

    private static ConversationId ResolveActiveConversationId(string? currentThreadId)
        => !string.IsNullOrWhiteSpace(currentThreadId) && ConversationId.TryParse(currentThreadId, out var parsed)
            ? parsed
            : ConversationId.Parse("main");

    public static void MapDevUIForIno(this WebApplication app)
    {
        app.MapAGUIServer(InoAgent, AguiPath);
        if (!IsEnabled(app.Environment, app.Configuration)) { return; }
        app.MapOpenAIResponses();
        app.MapOpenAIConversations();
        app.MapDevUI();
        RunsPage.Map(app);
    }
}
