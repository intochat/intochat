using Pulumi;
using Pulumi.AzureNative.Authorization;
using Pulumi.AzureNative.Consumption;

namespace DigitalBrain.Deployment.Pulumi;

public sealed record CostGuardrailsOptions
{
    public double MonthlyBudgetAmount { get; init; } = 100.0;
    public IReadOnlyList<string> AlertEmails { get; init; } = [];
    public IReadOnlyList<double> AlertThresholdsPercent { get; init; } = [80.0, 100.0];
    public bool EnforceConsumptionGuardrails { get; init; } = true;
    public double MaxContainerCpu { get; init; } = 2.0;
    public double MaxContainerMemoryGi { get; init; } = 4.0;
    public int MaxReplicasLimit { get; init; } = 3;
    public DateTimeOffset? BudgetStartUtc { get; init; }
}

public sealed record CostGuardrailsResult(
    Budget? Budget,
    PolicyDefinition? ContainerAppsPolicyDefinition,
    PolicyAssignment? ContainerAppsPolicyAssignment);
