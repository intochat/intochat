using System.Globalization;
using DigitalBrain.Deployment.Pulumi;
using Pulumi;
using Pulumi.AzureNative.App;
using Pulumi.AzureNative.Authorization;
using Pulumi.AzureNative.KeyVault;
using Pulumi.AzureNative.ManagedIdentity;

namespace IntoChat.OS.Deployment;

internal static class IntoChatOsStackEnvironment
{
    internal static CustomResourceOptions CreateAppOptions(ManagedEnvironmentsStorage? storage, List<RoleAssignment> roleAssignments)
    {
        var appOptions = new CustomResourceOptions();
        if (storage is not null)
        {
            appOptions.DependsOn.Add(storage);
        }

        foreach (var role in roleAssignments)
        {
            appOptions.DependsOn.Add(role);
        }

        return appOptions;
    }

    internal static Input<string> ResolveImage(string? explicitImage, Input<string>? registryServer, string defaultRepositoryTag)
    {
        if (!string.IsNullOrWhiteSpace(explicitImage))
        {
            return explicitImage.Trim();
        }

        if (registryServer is not null)
        {
            return registryServer.Apply(server => $"{server.TrimEnd('/')}/{defaultRepositoryTag}");
        }

        throw new InvalidOperationException($"Container image for '{defaultRepositoryTag}' requires either an explicit image reference or a container registry server.");
    }

    internal static Dictionary<string, Input<string>> BuildOsEnvironmentVariables(
        DeploymentNaming naming,
        UserAssignedIdentity osIdentity,
        StorageAccountDeployment storage,
        Output<string> vaultUri,
        IntoChatOsStackOptions options)
    {
        var env = new Dictionary<string, Input<string>>(StringComparer.Ordinal)
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Production",
            ["IntoChatOS__Topology"] = "cloud",
            ["IntoChatOS__Auth__Posture"] = "Secured",
            ["IntoChatOS__ForwardedHeaders__ForwardLimit"] = "2",
            ["AZURE_CLIENT_ID"] = osIdentity.ClientId,
            ["IntoChatOS__Cloud__Storage"] = storage.Account.PrimaryEndpoints.Apply(static endpoints => endpoints.Blob),
            ["IntoChatOS__Cloud__KeyVault"] = vaultUri,
            ["Orleans__ClusterId"] = naming.Stem,
            ["Orleans__ServiceId"] = naming.Stem,
            ["IntoChatOS__Home"] = $"{IntoChatOsStack.WorkspacesMountPath}/brain",
        };
        AddOptionalOsEnvironment(naming, options, env);
        return env;
    }

    internal static bool HasVaultSecret(
        string secretName,
        IReadOnlyDictionary<string, string?> normalizedSecrets,
        IReadOnlyDictionary<string, Secret> writtenSecrets,
        IReadOnlySet<string>? existingVaultSecrets)
        => writtenSecrets.ContainsKey(secretName)
            || normalizedSecrets.ContainsKey(secretName)
            || (existingVaultSecrets?.Contains(secretName) ?? false);

    private static void AddOptionalOsEnvironment(DeploymentNaming naming, IntoChatOsStackOptions options, Dictionary<string, Input<string>> env)
    {
        if (options.IncludeSandbox)
        {
            env["IntoChatOS__Modules__sandbox__Options__Url"] = $"http://{naming.ContainerAppName("sandbox")}";
        }

        if (options.IncludeDevBox)
        {
            env["INTOCHAT_DEVBOX_AGENT_URL"] = $"http://{naming.ContainerAppName("devbox")}";
            env["INTOCHAT_DEVBOX_WORKSPACES_ROOT"] = IntoChatOsStack.WorkspacesMountPath;
        }

        if (options.ComputeMonthlyBudgetMicros is { } budgetMicros)
        {
            env["IntoChatOS__Modules__flutter__Options__Compute__MonthlyBudgetMicros"] = budgetMicros.ToString(CultureInfo.InvariantCulture);
        }

        foreach (var (key, value) in options.ExtraOsEnvironmentVariables ?? new Dictionary<string, string>())
        {
            if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value))
            {
                env[key] = value;
            }
        }
    }
}
