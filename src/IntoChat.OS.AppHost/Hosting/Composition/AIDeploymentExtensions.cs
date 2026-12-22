using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Aspire.Hosting;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Web;
using IntoChat.OS.Modules.Web.Aspire.Hosting;

namespace IntoChat.OS.Aspire.Hosting;

public static class AIDeploymentExtensions
{
    public static IResourceBuilder<IntoChatOSResource> WithAI(
        this IResourceBuilder<IntoChatOSResource> os,
        Action<AIDeployment> configure)
    {
        ArgumentNullException.ThrowIfNull(os);
        _ = os.Resource.Composition.WithAI(configure);
        return os;
    }

    public static IntoChatOSBuilder WithAI(this IntoChatOSBuilder os, Action<AIDeployment> configure)
    {
        ArgumentNullException.ThrowIfNull(os);
        ArgumentNullException.ThrowIfNull(configure);
        var profile = os.Profile ?? throw new InvalidOperationException($"{nameof(WithAI)} needs the deployment from builder.AddIntoChatOS(name).");
        var deployment = new AIDeployment();
        configure(deployment);

        var plan = deployment.Resolve(profile, os.ApplicationBuilder.Configuration);
        os = os.WithHosting<AIModuleHosting, AIOptions>(plan.Ai);
        os = ApplyDevicePlan(os, profile, plan.Devices);
        if (plan.Web is not null && profile.IsEnabled("webtools"))
        {
            os = os.WithHosting<WebModuleHosting, WebModuleOptions>(plan.Web);
        }

        if (plan.Mcp is not null && profile.IsEnabled("mcp"))
        {
            os = os.WithSubModule<PluginsModule, McpModuleOptions>("mcp", plan.Mcp);
        }

        return os;
    }

    private static IntoChatOSBuilder ApplyDevicePlan(IntoChatOSBuilder os, DeploymentProfile profile, DevicesOptions? devices)
    {
        if (devices is not null && profile.IsEnabled("devices"))
        {
            if (devices.Ollama.Enabled
                && string.Equals(devices.Ollama.Endpoint, IntoChatOSNames.LocalOllamaEndpoint, StringComparison.OrdinalIgnoreCase))
            {
                AIHostingExtensions.EnsureAutoOllamaContainer(os, devices.Ollama.Endpoint);
            }

            return os.WithSubModule<AIModule, DevicesOptions>("devices", devices);
        }

        if (devices is null)
        {
            var section = ModuleConfiguration.ModuleOptionsSection("devices");
            os.SetDefaultSetting($"{section}:Ollama:Enabled", "false");
            os.SetDefaultSetting($"{section}:FoundryLocal:Enabled", "false");
            os.SetDefaultSetting($"{section}:SherpaOnnx:Enabled", "false");
            if (profile.Cloud)
            {
                os.SetDefaultSetting($"{section}:LlamaCpp:Enabled", "false");
            }
        }

        return os;
    }
}
