using System.Globalization;
using Pulumi;
using Pulumi.AzureNative.Authorization;
using Pulumi.AzureNative.Consumption;
using Pulumi.AzureNative.Consumption.Inputs;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Options for RG-scoped budget and Consumption Container Apps cost guardrails.
/// </summary>
public sealed record CostGuardrailsOptions
{
    /// <summary>Monthly budget limit in subscription currency (must be &gt; 0 to create a budget).</summary>
    public double MonthlyBudgetAmount { get; init; } = 100.0;

    /// <summary>Alert recipient email addresses for budget threshold notifications.</summary>
    public IReadOnlyList<string> AlertEmails { get; init; } = [];

    /// <summary>Actual spend threshold percentages that trigger notifications.</summary>
    public IReadOnlyList<double> AlertThresholdsPercent { get; init; } = [80.0, 100.0];

    /// <summary>When <see langword="true"/>, deploys RG-scoped policy guardrails enforcing Consumption ACA limits.</summary>
    public bool EnforceConsumptionGuardrails { get; init; } = true;

    /// <summary>Maximum allowed vCPU per container (defaults to <c>2.0</c>, permitting <c>devbox</c> up to <c>2.0 vCPU / 4Gi</c>).</summary>
    public double MaxContainerCpu { get; init; } = 2.0;

    /// <summary>Maximum allowed memory in GiB per container (defaults to <c>4.0</c>).</summary>
    public double MaxContainerMemoryGi { get; init; } = 4.0;

    /// <summary>Maximum allowed <c>maxReplicas</c> per Container App (defaults to <c>3</c>).</summary>
    public int MaxReplicasLimit { get; init; } = 3;

    /// <summary>Optional fixed start timestamp used for deterministic budget time windows.</summary>
    public DateTimeOffset? BudgetStartUtc { get; init; }
}

/// <summary>
/// Outputs produced by <see cref="CostGuardrailsFactory"/>.
/// </summary>
public sealed record CostGuardrailsResult(
    Budget? Budget,
    PolicyDefinition? ContainerAppsPolicyDefinition,
    PolicyAssignment? ContainerAppsPolicyAssignment);

/// <summary>
/// Typed factory for RG-scoped Consumption budgets and Container Apps Consumption cost guardrails
/// (permitting DevBox up to <c>2.0 vCPU / 4Gi</c>).
/// </summary>
public static class CostGuardrailsFactory
{
    /// <summary>
    /// Creates an RG-scoped <see cref="Budget"/> and optional Consumption ACA <see cref="PolicyAssignment"/>.
    /// </summary>
    public static CostGuardrailsResult CreateGuardrails(
        DeploymentNaming naming,
        Input<string> resourceGroupScope,
        CostGuardrailsOptions options,
        CustomResourceOptions? resourceOptions = null)
    {
        ArgumentNullException.ThrowIfNull(naming);
        ArgumentNullException.ThrowIfNull(resourceGroupScope);
        ArgumentNullException.ThrowIfNull(options);

        Budget? budget = null;
        if (options.MonthlyBudgetAmount > 0 && options.AlertEmails.Count > 0)
        {
            budget = CreateBudget(
                "rg-cost-budget",
                naming.BudgetName(),
                resourceGroupScope,
                options,
                resourceOptions);
        }

        PolicyDefinition? policyDefinition = null;
        PolicyAssignment? policyAssignment = null;
        if (options.EnforceConsumptionGuardrails)
        {
            (policyDefinition, policyAssignment) = CreateContainerAppsConsumptionPolicy(
                naming,
                resourceGroupScope,
                options,
                resourceOptions);
        }

        return new CostGuardrailsResult(budget, policyDefinition, policyAssignment);
    }

    /// <summary>
    /// Creates an RG-scoped Azure Consumption <see cref="Budget"/>.
    /// </summary>
    public static Budget CreateBudget(
        string logicalName,
        string budgetName,
        Input<string> resourceGroupScope,
        CostGuardrailsOptions options,
        CustomResourceOptions? resourceOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentException.ThrowIfNullOrWhiteSpace(budgetName);
        ArgumentNullException.ThrowIfNull(resourceGroupScope);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MonthlyBudgetAmount);

        // Deterministic anchor month (or explicit BudgetStartUtc) so subsequent monthly `pulumi up` runs
        // never shift StartDate forward onto an already-active Azure Consumption Budget.
        var startBase = (options.BudgetStartUtc ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)).ToUniversalTime();
        var monthStart = new DateTimeOffset(startBase.Year, startBase.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var monthEnd = monthStart.AddYears(5);

        var notifications = new InputMap<NotificationArgs>();
        var emails = new InputList<string>();
        foreach (var email in options.AlertEmails)
        {
            if (!string.IsNullOrWhiteSpace(email))
            {
                emails.Add(email.Trim());
            }
        }

        foreach (var threshold in options.AlertThresholdsPercent)
        {
            if (threshold <= 0)
            {
                continue;
            }

            var key = string.Create(
                CultureInfo.InvariantCulture,
                $"Actual_GreaterThan_{threshold:0}");
            notifications.Add(key, new NotificationArgs
            {
                Enabled = true,
                Operator = "GreaterThan",
                Threshold = threshold,
                ThresholdType = "Actual",
                ContactEmails = emails,
            });
        }

        return new Budget(
            logicalName,
            new BudgetArgs
            {
                BudgetName = budgetName,
                Scope = resourceGroupScope,
                Amount = options.MonthlyBudgetAmount,
                Category = "Cost",
                TimeGrain = "Monthly",
                TimePeriod = new BudgetTimePeriodArgs
                {
                    StartDate = monthStart.ToString("yyyy-MM-dd'T'00:00:00'Z'", CultureInfo.InvariantCulture),
                    EndDate = monthEnd.ToString("yyyy-MM-dd'T'00:00:00'Z'", CultureInfo.InvariantCulture),
                },
                Notifications = notifications,
            },
            resourceOptions);
    }

    /// <summary>
    /// Creates an Azure Policy denying dedicated ACA workload tiers and oversized container allocations
    /// (allowing Consumption apps including DevBox up to <c>2.0 vCPU / 4Gi</c>) and assigns it strictly
    /// at <paramref name="resourceGroupScope"/>.
    /// </summary>
    public static (PolicyDefinition Definition, PolicyAssignment Assignment) CreateContainerAppsConsumptionPolicy(
        DeploymentNaming naming,
        Input<string> resourceGroupScope,
        CostGuardrailsOptions options,
        CustomResourceOptions? resourceOptions = null)
    {
        ArgumentNullException.ThrowIfNull(naming);
        ArgumentNullException.ThrowIfNull(resourceGroupScope);
        ArgumentNullException.ThrowIfNull(options);

        var policyName = naming.PolicyName("deny-aca-oversized");
        var definition = new PolicyDefinition(
            "policy-def-aca-consumption",
            new PolicyDefinitionArgs
            {
                PolicyDefinitionName = policyName,
                Mode = "All",
                PolicyType = "Custom",
                DisplayName = $"Enforce Consumption ACA guardrails ({naming.Stem})",
                Description = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Denies Container Apps outside Consumption or exceeding {options.MaxContainerCpu:0.##} vCPU, {options.MaxContainerMemoryGi:0.##}Gi, or {options.MaxReplicasLimit} replicas."),
                PolicyRule = BuildContainerAppsGuardrailRule(options),
            },
            resourceOptions);

        var assignment = new PolicyAssignment(
            "policy-assign-aca-consumption",
            new PolicyAssignmentArgs
            {
                PolicyAssignmentName = policyName,
                Scope = resourceGroupScope,
                DisplayName = $"Consumption ACA guardrails ({naming.Stem})",
                PolicyDefinitionId = definition.Id,
                EnforcementMode = EnforcementMode.Default,
            },
            resourceOptions);

        return (definition, assignment);
    }

    internal static Dictionary<string, object?> BuildContainerAppsGuardrailRule(CostGuardrailsOptions options)
    {
        var maxMemoryString = string.Create(CultureInfo.InvariantCulture, $"{options.MaxContainerMemoryGi:0.##}Gi");

        return new Dictionary<string, object?>
        {
            ["if"] = new Dictionary<string, object?>
            {
                ["anyOf"] = new object[]
                {
                    new Dictionary<string, object?>
                    {
                        ["allOf"] = new object[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["field"] = "type",
                                ["equals"] = "Microsoft.App/managedEnvironments",
                            },
                            new Dictionary<string, object?>
                            {
                                ["count"] = new Dictionary<string, object?>
                                {
                                    ["field"] = "Microsoft.App/managedEnvironments/workloadProfiles[*]",
                                    ["where"] = new Dictionary<string, object?>
                                    {
                                        ["field"] = "Microsoft.App/managedEnvironments/workloadProfiles[*].workloadProfileType",
                                        ["notEquals"] = "Consumption",
                                    },
                                },
                                ["greater"] = 0,
                            },
                        },
                    },
                    new Dictionary<string, object?>
                    {
                        ["allOf"] = new object[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["field"] = "type",
                                ["equals"] = "Microsoft.App/containerApps",
                            },
                            new Dictionary<string, object?>
                            {
                                ["anyOf"] = new object[]
                                {
                                    new Dictionary<string, object?>
                                    {
                                        ["field"] = "Microsoft.App/containerApps/template.scale.maxReplicas",
                                        ["greater"] = options.MaxReplicasLimit,
                                    },
                                    new Dictionary<string, object?>
                                    {
                                        ["count"] = new Dictionary<string, object?>
                                        {
                                            ["field"] = "Microsoft.App/containerApps/template.containers[*]",
                                            ["where"] = new Dictionary<string, object?>
                                            {
                                                ["anyOf"] = new object[]
                                                {
                                                    new Dictionary<string, object?>
                                                    {
                                                        ["field"] = "Microsoft.App/containerApps/template.containers[*].resources.cpu",
                                                        ["greater"] = options.MaxContainerCpu,
                                                    },
                                                    new Dictionary<string, object?>
                                                    {
                                                        ["allOf"] = new object[]
                                                        {
                                                            new Dictionary<string, object?>
                                                            {
                                                                ["field"] = "Microsoft.App/containerApps/template.containers[*].resources.memory",
                                                                ["exists"] = "true",
                                                            },
                                                            new Dictionary<string, object?>
                                                            {
                                                                ["field"] = "Microsoft.App/containerApps/template.containers[*].resources.memory",
                                                                ["notIn"] = AllowedMemoryValues(options.MaxContainerMemoryGi, maxMemoryString),
                                                            },
                                                        },
                                                    },
                                                },
                                            },
                                        },
                                        ["greater"] = 0,
                                    },
                                },
                            },
                        },
                    },
                },
            },
            ["then"] = new Dictionary<string, object?>
            {
                ["effect"] = "deny",
            },
        };
    }

    private static readonly (double Gi, string[] Spellings)[] ConsumptionMemoryTiers =
    [
        (0.25, ["0.25Gi"]),
        (0.5, ["0.5Gi"]),
        (0.75, ["0.75Gi"]),
        (1.0, ["1Gi", "1.0Gi"]),
        (1.25, ["1.25Gi"]),
        (1.5, ["1.5Gi"]),
        (1.75, ["1.75Gi"]),
        (2.0, ["2Gi", "2.0Gi"]),
        (2.5, ["2.5Gi"]),
        (3.0, ["3Gi", "3.0Gi"]),
        (3.5, ["3.5Gi"]),
        (4.0, ["4Gi", "4.0Gi"]),
    ];

    internal static string[] AllowedMemoryValues(double maxMemoryGi, string maxMemoryString)
    {
        var values = new List<string>();
        foreach (var (gi, spellings) in ConsumptionMemoryTiers)
        {
            if (gi <= maxMemoryGi + 1e-6)
            {
                values.AddRange(spellings);
            }
        }

        if (!values.Contains(maxMemoryString, StringComparer.OrdinalIgnoreCase))
        {
            values.Add(maxMemoryString);
        }

        return [.. values];
    }
}
