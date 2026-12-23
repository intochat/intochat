using IntoChat.Modules.Configuration;
using IntoChat.Aspire.Hosting;
using IntoChat.Modules.AI;

namespace IntoChat.Modules.AI.Aspire.Hosting;

public static class AIHostingExtensions
{
    public const string SystemOneResourceName = "systemone";
    public const string SystemOneApiKeyLocal = "local";

    internal static readonly string EnableSensitiveDataEnvironmentKey =
        ModuleConfiguration.EnvironmentName($"{AiRuntimeOptions.Section}:{nameof(AiRuntimeOptions.EnableSensitiveTelemetry)}");

    private static AIHostingState State(IntoChatOSModuleBuilder<AIModuleHosting> module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.GetOrAddProjection(brain => new AIHostingState(brain, module.Resource));
    }

    internal static void EnsureAutoOllamaContainer(IntoChatOSBuilder brain, string endpoint)
    {
        if (brain.ApplicationBuilder.ExecutionContext.IsPublishMode
            || !OllamaContainerOptions.Bind(brain.ApplicationBuilder.Configuration).AutoContainer
            || AIHostingState.IsHostOllamaListening(endpoint))
        {
            return;
        }

        _ = State(new IntoChatOSModuleBuilder<AIModuleHosting>(brain)).EnsureOllama();
    }

    internal static void ConfigureDeclaration(IntoChatOSBuilder brain, AiRuntimeOptions options)
    {
        var module = new IntoChatOSModuleBuilder<AIModuleHosting>(brain);
        var state = State(module);
        state.EnableSensitiveData = options.EnableSensitiveTelemetry || brain.ApplicationBuilder.ExecutionContext.IsRunMode;
    }
}
