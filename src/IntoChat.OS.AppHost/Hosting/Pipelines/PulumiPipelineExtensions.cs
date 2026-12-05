using System.Collections;
using Aspire.Hosting;
using DigitalBrain.Deployment.Pulumi;
using IntoChat.OS.Deployment;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>
/// Registers Aspire pipeline steps (<c>validate</c>, <c>pulumi-preview</c>, <c>pulumi-up</c>)
/// backed by <see cref="IntoChatOsStack"/>, <see cref="IntoChatOsIntegrations"/>, and
/// <see cref="PulumiAspireExtensions"/>.
/// </summary>
public static class PulumiPipelineExtensions
{
    public const string ValidateStepName = PulumiAspireExtensions.ValidateStepName;
    public const string PulumiPreviewStepName = PulumiAspireExtensions.PreviewStepName;
    public const string PulumiUpStepName = PulumiAspireExtensions.UpStepName;

    public static IDistributedApplicationBuilder AddPulumiDeployment(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var variables = CollectVariables(builder.Configuration);
        var stackName = GetValue(variables, "Pulumi:Stack")
            ?? GetValue(variables, "DEPLOY_ENV")
            ?? "test";
        var repoRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
        var workDir = Path.Combine(repoRoot, "artifacts", "pulumi", stackName);
        var enabledIntegrations = ParseIntegrations(
            GetValue(variables, "ENABLED_INTEGRATIONS") ?? GetValue(variables, "Pulumi:Integrations"));
        var includeSandbox = !string.Equals(
            GetValue(variables, "INTOCHAT_INCLUDE_SANDBOX"),
            "false",
            StringComparison.OrdinalIgnoreCase);

        var preflightOptions = IntoChatOsIntegrations.BuildPreflightOptions(
            environment: stackName,
            enabledIntegrations: enabledIntegrations,
            variables: variables,
            includeSandbox: includeSandbox,
            gitHubRepository: GetValue(variables, "GITHUB_REPOSITORY"));

        var options = new PulumiAspireOptions
        {
            ProjectName = "intochat-os",
            StackName = stackName,
            WorkDirectory = workDir,
            AzureLocation = GetValue(variables, "AZURE_LOCATION") ?? GetValue(variables, "Pulumi:Location"),
            PreflightOptions = preflightOptions,
        };

        return PulumiAspireExtensions.AddPulumiDeployment(
            builder,
            options,
            IntoChatOsStack.CreateProgram(() =>
                IntoChatOsStackOptions.FromVariables(stackName, CollectVariables(builder.Configuration))));
    }

    private static Dictionary<string, string?> CollectVariables(IConfiguration configuration)
    {
        var variables = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && !string.IsNullOrWhiteSpace(key))
            {
                variables[key] = entry.Value as string;
            }
        }

        foreach (var pair in configuration.AsEnumerable())
        {
            if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
            {
                variables[pair.Key] = pair.Value;
            }
        }

        return variables;
    }

    private static string? GetValue(IReadOnlyDictionary<string, string?> variables, string key)
        => variables.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;

    private static string[] ParseIntegrations(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return
        [
            .. raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase),
        ];
    }
}
