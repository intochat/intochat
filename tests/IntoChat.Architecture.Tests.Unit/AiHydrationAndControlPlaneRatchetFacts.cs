using System.Reflection;
using IntoChat.Sdk.AI;
using IntoChat.Software.Assistant.Contracts;
using Microsoft.Extensions.Hosting;
using Orleans;
using Orleans.Concurrency;

namespace IntoChat.Architecture.Tests.Unit;

public sealed class AiHydrationAndControlPlaneRatchetFacts
{
    [Fact]
    public void ZeroResponseTimeoutHacksExistOnAiContractsOrAssistantGrains()
    {
        var aiAndAssistantTypes = ProductionArchitecture.Types
            .Where(static t =>
                t.Assembly.GetName().Name == "IntoChat.Software.Assistant"
                || (t.Assembly.GetName().Name == "IntoChat.Sdk.AI"
                    && t.Namespace == "IntoChat.Sdk.AI"))
            .ToArray();

        Assert.NotEmpty(aiAndAssistantTypes);
        foreach (var type in aiAndAssistantTypes)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var hasResponseTimeout = method.GetCustomAttributes(inherit: false)
                    .Any(static a => string.Equals(a.GetType().Name, "ResponseTimeoutAttribute", StringComparison.Ordinal));
                Assert.False(hasResponseTimeout, $"Forbidden [ResponseTimeout] hack found on {type.FullName}.{method.Name}.");
            }
        }
    }

    [Fact]
    public void ControlPlaneAndDataPlaneSeparationIsEnforced()
    {
        var modelTransfer = ProductionArchitecture.Types.FirstOrDefault(static t =>
            string.Equals(t.Name, "ModelTransfer", StringComparison.Ordinal)
            && t.Assembly.GetName().Name == "IntoChat.Software.Assistant");
        Assert.NotNull(modelTransfer);
        Assert.True(typeof(IModelTransfer).IsAssignableFrom(modelTransfer));
        Assert.True(typeof(IRemindable).IsAssignableFrom(modelTransfer));

        var transferWorker = ProductionArchitecture.Types.FirstOrDefault(static t =>
            string.Equals(t.Name, "ModelTransferWorker", StringComparison.Ordinal));
        Assert.NotNull(transferWorker);
        Assert.True(typeof(BackgroundService).IsAssignableFrom(transferWorker));

        var turnCoordinator = ProductionArchitecture.Types.FirstOrDefault(static t =>
            string.Equals(t.Name, "AgentTurnCoordinator", StringComparison.Ordinal)
            && t.Assembly.GetName().Name == "IntoChat.Software.Assistant");
        Assert.NotNull(turnCoordinator);
        Assert.True(typeof(IAgentTurnCoordinator).IsAssignableFrom(turnCoordinator));
        Assert.NotNull(turnCoordinator.GetCustomAttribute<ReentrantAttribute>());

        var cancelMethod = typeof(IAgentTurnCoordinator).GetMethod(nameof(IAgentTurnCoordinator.CancelAsync));
        Assert.NotNull(cancelMethod);
        Assert.NotNull(cancelMethod.GetCustomAttribute<AlwaysInterleaveAttribute>());

        Assert.DoesNotContain(ProductionArchitecture.Types, static t =>
            t.Assembly.GetName().Name == "IntoChat.Software.Assistant"
            && t.Name is "ActiveTurnRegistry" or "AgentTurnWorkQueue" or "AgentTurnWorker");

        var governor = ProductionArchitecture.Types.FirstOrDefault(static t =>
            string.Equals(t.Name, "LocalMemoryGovernor", StringComparison.Ordinal));
        Assert.NotNull(governor);
        Assert.True(typeof(IHostedService).IsAssignableFrom(governor));
        Assert.True(typeof(IAsyncDisposable).IsAssignableFrom(governor));
        Assert.False(typeof(Grain).IsAssignableFrom(governor));
    }
}
