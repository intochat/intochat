using ModelRole = IntoChat.Sdk.AI.Models.ModelRole;
using IntoChat.Host.Configuration;
using IntoChat.Software.Assistant;
using IntoChat.Software.Assistant.Contracts;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Devices;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
using IntoChat.Mcp;
using IntoChat.Sdk.Tools;
using IntoChat.Software.Browser.Contracts;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting;

internal sealed record AIDeploymentPlan(
    AssistantOptions Ino,
    DevicesOptions? Devices,
    WebModuleOptions? Web,
    McpModuleOptions? Mcp);

public sealed class AIDeployment
{
    private DeviceDeployment? _device;
    private CloudDeployment? _cloud;
    private WebDeployment? _web;

    public AIDeployment Device(Action<DeviceDeployment> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(_device ??= new DeviceDeployment());
        return this;
    }

    public AIDeployment Cloud(Action<CloudDeployment> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(_cloud ??= new CloudDeployment());
        return this;
    }

    public AIDeployment Web(Action<WebDeployment> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(_web ??= new WebDeployment());
        return this;
    }

    public AIDeployment Profile(AIProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.HasDevice)
        {
            Device(d => d.Roles(r => BindRoles(r, profile.DeviceRoles)));
        }

        if (profile.HasCloud)
        {
            var usesFoundry = profile.CloudRoles.Any(static kv => kv.Value.Provider == AiProvider.AzureFoundry);
            Cloud(c =>
            {
                if (usesFoundry)
                {
                    c.AzureFoundry();
                }

                c.Roles(r => BindRoles(r, profile.CloudRoles));
            });
        }

        return this;
    }

    internal AIDeploymentPlan Resolve(DeploymentProfile profile, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(configuration);

        var ino = new AssistantOptions();
        var devices = ResolveDevicePlan(profile, configuration);
        var (web, mcp) = ResolveWebPlan(profile);
        return new AIDeploymentPlan(ino, devices, web, mcp);
    }

    private DevicesOptions? ResolveDevicePlan(DeploymentProfile profile, IConfiguration configuration)
    {
        if (!profile.UsesDevice || _device is null)
        {
            return null;
        }

        var localModel = configuration[IntoChatOSHostingOptions.LocalModelKey];
        var devices = BuildDevicesOptions(_device);
        devices.Prefetch = BuildPrefetchList(_device, localModel);
        return devices;
    }

    private static DevicesOptions BuildDevicesOptions(DeviceDeployment device)
    {
        var options = new DevicesOptions
        {
            Ollama = new OllamaRuntimeOptions
            {
                Enabled = device.OllamaEnabled,
                Endpoint = device.OllamaEndpoint ?? IntoChatOSNames.LocalOllamaEndpoint,
            },
            FoundryLocal = new FoundryLocalRuntimeOptions { Enabled = device.FoundryLocalEnabled },
            LlamaCpp = new LlamaCppRuntimeOptions { Enabled = device.LlamaCppEnabled },
        };
        foreach (var (name, url) in device.Attached)
        {
            options.Attach[name] = new AttachedRuntimeOptions { Url = url };
        }

        return options;
    }

    private static List<string> BuildPrefetchList(DeviceDeployment device, string? localModel)
    {
        var prefetch = new List<string>();
        foreach (var card in device.PrefetchCards)
        {
            AddDistinct(prefetch, card.Id.Value);
        }

        foreach (var role in new[] { ModelRole.Hear, ModelRole.Speak, ModelRole.Embed })
        {
            if (device.RoleBindings.Bindings.TryGetValue(role, out var card))
            {
                AddDistinct(prefetch, card.Id.Value);
            }
        }

        if (!string.IsNullOrWhiteSpace(localModel))
        {
            var trimmed = localModel.Trim();
            var resolved = KnownModels.Find(trimmed)?.Id.Value ?? trimmed;
            AddDistinct(prefetch, resolved);
        }

        return prefetch;
    }

    private (WebModuleOptions? Web, McpModuleOptions? Mcp) ResolveWebPlan(DeploymentProfile profile)
    {
        if (_web is null)
        {
            return (null, null);
        }

        var provider = _web.SearXngEnabled && profile.UsesDevice && (!_web.BraveEnabled || _web.BraveCloudOnly)
            ? SearchProvider.Searxng
            : !profile.UsesDevice && _web.BraveEnabled
                ? SearchProvider.Brave
                : SearchProvider.Free;
        var web = new WebModuleOptions
        {
            Provider = provider,
            SearxngUrl = provider is SearchProvider.Searxng or SearchProvider.Free ? new Uri("http://localhost:8080") : null,
        };
        var mcp = new McpModuleOptions();
        mcp.Servers["microsoft-learn"].Enabled = _web.MicrosoftLearnEnabled;
        return (web, mcp);
    }

    private static void BindRoles(RoleBindings bindings, IEnumerable<KeyValuePair<ModelRole, ModelCard>> roles)
    {
        foreach (var (role, card) in roles)
        {
            bindings.Bind(role, card);
        }
    }

    private static void AddDistinct(List<string> list, string id)
    {
        if (!list.Contains(id, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(id);
        }
    }
}
