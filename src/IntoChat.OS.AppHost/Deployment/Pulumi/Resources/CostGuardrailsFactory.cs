using System.Globalization;
using Pulumi;
using Pulumi.AzureNative.Authorization;
using Pulumi.AzureNative.Consumption;
using Pulumi.AzureNative.Consumption.Inputs;

namespace DigitalBrain.Deployment.Pulumi;

public static class CostGuardrailsFactory
{
    private static readonly (double Gi, string[] Spellings)[] ConsumptionMemoryTiers =
    [
        (0.25, ["0.25Gi"]), (0.5, ["0.5Gi"]), (0.75, ["0.75Gi"]),
        (1.0, ["1Gi", "1.0Gi"]), (1.25, ["1.25Gi"]), (1.5, ["1.5Gi"]), (1.75, ["1.75Gi"]),
        (2.0, ["2Gi", "2.0Gi"]), (2.5, ["2.5Gi"]), (3.0, ["3Gi", "3.0Gi"]),
        (3.5, ["3.5Gi"]), (4.0, ["4Gi", "4.0Gi"]),
    ];

    public static CostGuardrailsResult CreateGuardrails(DeploymentNaming naming, Input<string> resourceGroupScope, CostGuardrailsOptions options, CustomResourceOptions? resourceOptions = null)
    {
        ArgumentNullException.ThrowIfNull(naming);
        ArgumentNullException.ThrowIfNull(resourceGroupScope);
        ArgumentNullException.ThrowIfNull(options);

        Budget? budget = options.MonthlyBudgetAmount > 0 && options.AlertEmails.Count > 0
            ? CreateBudget("rg-cost-budget", naming.BudgetName(), resourceGroupScope, options, resourceOptions)
            : null;
        PolicyDefinition? definition = null;
        PolicyAssignment? assignment = null;
        if (options.EnforceConsumptionGuardrails)
        {
            (definition, assignment) = CreateContainerAppsConsumptionPolicy(naming, resourceGroupScope, options, resourceOptions);
        }

        return new CostGuardrailsResult(budget, definition, assignment);
    }

    public static Budget CreateBudget(string logicalName, string budgetName, Input<string> resourceGroupScope, CostGuardrailsOptions options, CustomResourceOptions? resourceOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentException.ThrowIfNullOrWhiteSpace(budgetName);
        ArgumentNullException.ThrowIfNull(resourceGroupScope);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MonthlyBudgetAmount);

        var startBase = (options.BudgetStartUtc ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)).ToUniversalTime();
        var monthStart = new DateTimeOffset(startBase.Year, startBase.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var notifications = BuildNotifications(options);
        return new Budget(logicalName, new BudgetArgs
        {
            BudgetName = budgetName,
            Scope = resourceGroupScope,
            Amount = options.MonthlyBudgetAmount,
            Category = "Cost",
            TimeGrain = "Monthly",
            TimePeriod = new BudgetTimePeriodArgs
            {
                StartDate = monthStart.ToString("yyyy-MM-dd'T'00:00:00'Z'", CultureInfo.InvariantCulture),
                EndDate = monthStart.AddYears(5).ToString("yyyy-MM-dd'T'00:00:00'Z'", CultureInfo.InvariantCulture),
            },
            Notifications = notifications,
        }, resourceOptions);
    }

    public static (PolicyDefinition Definition, PolicyAssignment Assignment) CreateContainerAppsConsumptionPolicy(DeploymentNaming naming, Input<string> resourceGroupScope, CostGuardrailsOptions options, CustomResourceOptions? resourceOptions = null)
    {
        ArgumentNullException.ThrowIfNull(naming);
        ArgumentNullException.ThrowIfNull(resourceGroupScope);
        ArgumentNullException.ThrowIfNull(options);

        var policyName = naming.PolicyName("deny-aca-oversized");
        var description = string.Create(CultureInfo.InvariantCulture, $"Denies Container Apps outside Consumption or exceeding {options.MaxContainerCpu:0.##} vCPU, {options.MaxContainerMemoryGi:0.##}Gi, or {options.MaxReplicasLimit} replicas.");
        var definition = new PolicyDefinition("policy-def-aca-consumption", new PolicyDefinitionArgs
        {
            PolicyDefinitionName = policyName,
            Mode = "All",
            PolicyType = "Custom",
            DisplayName = $"Enforce Consumption ACA guardrails ({naming.Stem})",
            Description = description,
            PolicyRule = BuildContainerAppsGuardrailRule(options),
        }, resourceOptions);

        var assignment = new PolicyAssignment("policy-assign-aca-consumption", new PolicyAssignmentArgs
        {
            PolicyAssignmentName = policyName,
            Scope = resourceGroupScope,
            DisplayName = $"Consumption ACA guardrails ({naming.Stem})",
            PolicyDefinitionId = definition.Id,
            EnforcementMode = EnforcementMode.Default,
        }, resourceOptions);

        return (definition, assignment);
    }

    internal static Dictionary<string, object?> BuildContainerAppsGuardrailRule(CostGuardrailsOptions options) => new()
    {
        ["if"] = new Dictionary<string, object?>
        {
            ["anyOf"] = new object[] { BuildManagedEnvironmentRule(), BuildContainerAppRule(options) },
        },
        ["then"] = new Dictionary<string, object?> { ["effect"] = "deny" },
    };

    internal static string[] AllowedMemoryValues(double maxMemoryGi, string maxMemoryString)
    {
        var values = new List<string>();
        foreach (var (gi, spellings) in ConsumptionMemoryTiers)
        {
            if (gi <= maxMemoryGi + 1e-6) { values.AddRange(spellings); }
        }
        if (!values.Contains(maxMemoryString, StringComparer.OrdinalIgnoreCase)) { values.Add(maxMemoryString); }
        return [.. values];
    }

    private static InputMap<NotificationArgs> BuildNotifications(CostGuardrailsOptions options)
    {
        var emails = new InputList<string>();
        foreach (var email in options.AlertEmails)
        {
            if (!string.IsNullOrWhiteSpace(email)) { emails.Add(email.Trim()); }
        }
        var notifications = new InputMap<NotificationArgs>();
        foreach (var threshold in options.AlertThresholdsPercent)
        {
            if (threshold <= 0) { continue; }
            var key = string.Create(CultureInfo.InvariantCulture, $"Actual_GreaterThan_{threshold:0}");
            notifications.Add(key, new NotificationArgs { Enabled = true, Operator = "GreaterThan", Threshold = threshold, ThresholdType = "Actual", ContactEmails = emails });
        }
        return notifications;
    }

    private static Dictionary<string, object?> BuildManagedEnvironmentRule() => new()
    {
        ["allOf"] = new object[]
        {
            new Dictionary<string, object?> { ["field"] = "type", ["equals"] = "Microsoft.App/managedEnvironments" },
            new Dictionary<string, object?>
            {
                ["count"] = new Dictionary<string, object?>
                {
                    ["field"] = "Microsoft.App/managedEnvironments/workloadProfiles[*]",
                    ["where"] = new Dictionary<string, object?> { ["field"] = "Microsoft.App/managedEnvironments/workloadProfiles[*].workloadProfileType", ["notEquals"] = "Consumption" },
                },
                ["greater"] = 0,
            },
        },
    };

    private static Dictionary<string, object?> BuildContainerAppRule(CostGuardrailsOptions options)
    {
        var maxMemoryString = string.Create(CultureInfo.InvariantCulture, $"{options.MaxContainerMemoryGi:0.##}Gi");
        return new()
        {
            ["allOf"] = new object[]
            {
                new Dictionary<string, object?> { ["field"] = "type", ["equals"] = "Microsoft.App/containerApps" },
                new Dictionary<string, object?>
                {
                    ["anyOf"] = new object[]
                    {
                        new Dictionary<string, object?> { ["field"] = "Microsoft.App/containerApps/template.scale.maxReplicas", ["greater"] = options.MaxReplicasLimit },
                        BuildContainerResourceCountRule(options.MaxContainerCpu, options.MaxContainerMemoryGi, maxMemoryString),
                    },
                },
            },
        };
    }

    private static Dictionary<string, object?> BuildContainerResourceCountRule(double maxCpu, double maxMemoryGi, string maxMemoryString) => new()
    {
        ["count"] = new Dictionary<string, object?>
        {
            ["field"] = "Microsoft.App/containerApps/template.containers[*]",
            ["where"] = new Dictionary<string, object?>
            {
                ["anyOf"] = new object[]
                {
                    new Dictionary<string, object?> { ["field"] = "Microsoft.App/containerApps/template.containers[*].resources.cpu", ["greater"] = maxCpu },
                    new Dictionary<string, object?>
                    {
                        ["allOf"] = new object[]
                        {
                            new Dictionary<string, object?> { ["field"] = "Microsoft.App/containerApps/template.containers[*].resources.memory", ["exists"] = "true" },
                            new Dictionary<string, object?> { ["field"] = "Microsoft.App/containerApps/template.containers[*].resources.memory", ["notIn"] = AllowedMemoryValues(maxMemoryGi, maxMemoryString) },
                        },
                    },
                },
            },
        },
        ["greater"] = 0,
    };
}
