using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Pipelines;
using DigitalBrain.Capabilities.Http;
using IntoChat.Aspire.Hosting;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Release;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Aspire.Hosting;

public static class RollingKernelUpgradeExtensions
{
    public const string RollKernelStepName = "roll-kernel";

    public static IDistributedApplicationBuilder AddRollingKernelUpgradePipeline(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddOsEgressHost(builder.Configuration);
        _ = builder.Services.AddEgressClient(CandidateVerificationExtensions.CandidateEgressClient, EgressPolicy.LoopbackAllowed);
        builder.Pipeline.AddStep(RollKernelStepName, context => RunPipelineStepAsync(builder, context));
        return builder;
    }

    internal static string[] ResolveRollingClusterInstances(IDistributedApplicationBuilder builder)
    {
        var explicitReplicas = !string.IsNullOrWhiteSpace(builder.Configuration[AspireModuleHosting.KernelReplicasKey])
            || builder.Configuration.GetSection(AspireModuleHosting.KernelReplicasKey).GetChildren().Any();
        var configured = explicitReplicas ? AspireModuleHosting.ResolveKernelInstances(builder.Configuration) : AspireModuleHosting.SovereignClusterInstances;
        var expected = ResourceNames.OsInstances(builder, configured);
        var present = expected.Where(name => builder.Resources.Any(r => string.Equals(r.Name, name, StringComparison.Ordinal))).ToArray();
        if (present.Length > 0)
        {
            return present;
        }

        var singleRole = ResourceNames.OsRoleFor(builder);
        return builder.Resources.Any(r => string.Equals(r.Name, singleRole, StringComparison.Ordinal)) ? [singleRole] : expected;
    }

    public static IResourceBuilder<T> WithRollKernelCommand<T>(
        this IResourceBuilder<T> gateway,
        IDistributedApplicationBuilder builder,
        IReadOnlyList<string> instanceNames)
        where T : IResourceWithEndpoints
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(instanceNames);

        var targets = instanceNames.ToArray();
        var gatewayUrl = GatewayUrl(builder);
        var repoRoot = RepoRoot(builder);
        return gateway.WithGovernedCommand(
            RollKernelStepName,
            "Roll Kernel",
            CommandAudience.GuardedConfirmation,
            context => RunCommandAsync(builder.Configuration, context, repoRoot, gatewayUrl, targets),
            new CommandOptions
            {
                IconName = "ArrowSync",
                Visibility = ResourceCommandVisibility.Api,
                Description = "Verify candidate, stage immutable binaries, roll os-b with 15s rollback guard, drain 8s, and roll os-a.",
            });
    }

    private static async Task RunPipelineStepAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var repoRoot = RepoRoot(builder);
        var gatewayUrl = GatewayUrl(builder);
        var instances = ResolveRollingClusterInstances(builder);
        await using var task = await context.ReportingStep.CreateTaskAsync($"Rolling kernel upgrade across [{string.Join(", ", instances)}]", context.CancellationToken);
        var op = ResolveOperator(context.Services, builder.Configuration, context.Logger, gatewayUrl);
        var coordinator = new RollingKernelUpgradeCoordinator(op, context.Services.GetService<TimeProvider>(), context.Logger);
        var report = await coordinator.ExecuteAsync(repoRoot, gatewayUrl, instances, cancellationToken: context.CancellationToken).ConfigureAwait(false);
        if (!report.Succeeded)
        {
            await task.FailAsync(report.Summary, context.CancellationToken);
            throw new InvalidOperationException(report.Summary);
        }

        await task.SucceedAsync(report.Summary, context.CancellationToken);
    }

    private static async Task<ExecuteCommandResult> RunCommandAsync(
        IConfiguration configuration,
        ExecuteCommandContext context,
        string repoRoot,
        string gatewayUrl,
        string[] targets)
    {
        var op = ResolveOperator(context.Services, configuration, context.Logger, gatewayUrl);
        var coordinator = new RollingKernelUpgradeCoordinator(op, context.Services.GetService<TimeProvider>(), context.Logger);
        var report = await coordinator.ExecuteAsync(repoRoot, gatewayUrl, targets, cancellationToken: context.CancellationToken).ConfigureAwait(false);
        return report.Succeeded ? CommandResults.Success(report.Summary) : CommandResults.Failure(report.Summary);
    }

    private static IRollingReplicaOperator ResolveOperator(IServiceProvider services, IConfiguration configuration, ILogger logger, string gatewayUrl)
        => services.GetService<IRollingReplicaOperator>()
            ?? new AspireRollingReplicaOperator(
                configuration,
                services.GetService<ISovereignRelease>(),
                services.GetRequiredService<IEgress>(),
                services.GetService<ResourceCommandService>(),
                services.GetService<TimeProvider>(),
                logger,
                services.GetService<DistributedApplicationModel>(),
                gatewayUrl);

    private static string RepoRoot(IDistributedApplicationBuilder builder)
        => Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));

    private static string GatewayUrl(IDistributedApplicationBuilder builder)
        => $"http://localhost:{builder.Configuration.GetValue(DeploymentProfile.UiPortKey, DeploymentProfile.DefaultUiPort)}";
}
