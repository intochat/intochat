using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Web;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

internal sealed record AIDeploymentPlan(
    AIOptions Ai,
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

        var ai = new AIOptions();
        var devices = ResolveDevicePlan(profile, configuration, ai);
        ResolveCloudRoles(profile, configuration, ai);
        var (web, mcp) = ResolveWebPlan(profile);
        return new AIDeploymentPlan(ai, devices, web, mcp);
    }

    private DevicesOptions? ResolveDevicePlan(DeploymentProfile profile, IConfiguration configuration, AIOptions ai)
    {
        if (!profile.UsesDevice)
        {
            return null;
        }

        var localModel = configuration[IntoChatOSHostingOptions.LocalModelKey];
        if (_device is null)
        {
            if (!string.IsNullOrWhiteSpace(localModel))
            {
                ai.Roles.Device[ModelRole.Chat] = KnownModels.Find(localModel.Trim())?.Id.Value ?? localModel.Trim();
            }

            return null;
        }

        foreach (var (role, card) in _device.RoleBindings.Bindings)
        {
            ai.Roles.Device[role] = card.Id.Value;
        }

        var devices = BuildDevicesOptions(_device);
        devices.Prefetch = BuildPrefetchList(_device, ai, localModel);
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

    private static List<string> BuildPrefetchList(DeviceDeployment device, AIOptions ai, string? localModel)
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
            ai.Roles.Device[ModelRole.Chat] = resolved;
            AddDistinct(prefetch, resolved);
        }

        return prefetch;
    }

    private void ResolveCloudRoles(DeploymentProfile profile, IConfiguration configuration, AIOptions ai)
    {
        if (_cloud is null) { return; }

        var bindAll = profile.UsesCloud || _device is null;
        if (!bindAll && !_cloud.RoleBindings.Bindings.Keys.Any(r => !ai.Roles.Device.ContainsKey(r))) { return; }

        ApplyCloudFoundry(_cloud, configuration, ai);
        foreach (var (role, card) in _cloud.RoleBindings.Bindings)
        {
            if (bindAll || !ai.Roles.Device.ContainsKey(role))
            {
                ai.WithRole(role, card, Where.Cloud);
            }
        }
    }

    private static void ApplyCloudFoundry(CloudDeployment cloud, IConfiguration configuration, AIOptions ai)
    {
        if (!cloud.AzureFoundryEnabled) { return; }

        var endpoint = cloud.AzureFoundryEndpoint ?? configuration[AIKeys.AzureFoundryEndpoint] ?? configuration["AZURE_AI_FOUNDRY_ENDPOINT"];
        if (!string.IsNullOrWhiteSpace(endpoint))
        {
            ai.AzureFoundry.Endpoint = endpoint.Trim();
        }

        ai.AzureFoundry.UseEntraId = true;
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
