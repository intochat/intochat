using IntoChat.Devices;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;

namespace IntoChat.Aspire.Hosting;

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
        AspireSoftwareProjector.ProjectAssistantSoftware(os, plan.Ino);
        os = ApplyDevicePlan(os, profile, plan.Devices);
        if (plan.Web is not null && profile.IsEnabled("intochat", "browser"))
        {
            AspireSoftwareProjector.ProjectWebSearchSoftware(os, plan.Web);
        }

        return os;
    }

    private static IntoChatOSBuilder ApplyDevicePlan(IntoChatOSBuilder os, DeploymentProfile profile, DevicesOptions? devices)
    {
        if (devices is null)
        {
            var section = $"{SoftwareConfiguration.Section("intochat", "assistant")}:Devices";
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
