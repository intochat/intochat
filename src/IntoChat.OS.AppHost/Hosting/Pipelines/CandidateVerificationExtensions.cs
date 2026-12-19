using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Pipelines;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Release;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Aspire.Hosting;

public static class CandidateVerificationExtensions
{
    public const string VerifyCandidateStepName = "verify-candidate";
    public const string CandidateEgressClient = "candidate-verification";
    public const string CandidateProjectRelativePath = "../IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj";

    public static IDistributedApplicationBuilder AddCandidateVerificationPipeline(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddOsEgressHost(builder.Configuration);
        _ = builder.Services.AddEgressClient(CandidateEgressClient, EgressPolicy.LoopbackAllowed);
        builder.Pipeline.AddStep(VerifyCandidateStepName, context => RunVerifyStepAsync(builder, context), requiredBy: WellKnownPipelineSteps.Publish);
        return builder;
    }

    public static IResourceBuilder<T> WithVerifyCandidateCommand<T>(this IResourceBuilder<T> candidate, CandidateResourceAnnotation annotation)
        where T : IResourceWithEndpoints
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(annotation);
        return candidate.WithGovernedCommand(
            "verify-candidate",
            "Verify Candidate",
            CommandAudience.GuardedConfirmation,
            RunVerifyCommandAsync,
            new CommandOptions
            {
                IconName = "ShieldCheckmark",
                Visibility = ResourceCommandVisibility.Api,
                Description = "Build the candidate from the current worktree, restart only kernel-candidate, run the MCP/GI simulation against :5082 and compare its scorecard with the stable baseline.",
                UpdateState = static ctx =>
                    string.Equals(ctx.ResourceSnapshot.State?.Text, KnownResourceStates.Running, StringComparison.Ordinal)
                        ? ResourceCommandState.Enabled
                        : ResourceCommandState.Disabled,
            });
    }

    private static async Task RunVerifyStepAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        await using var task = await context.ReportingStep.CreateTaskAsync(
            "Verifying the isolated candidate kernel against the stable baseline (:5082 vs :5080)",
            context.CancellationToken);
        CandidateVerificationReport report;
        try
        {
            var verifier = context.Services.GetService<CandidateVerifier>()
                ?? new CandidateVerifier(builder.Configuration, context.Services.GetService<ISovereignRelease>(), context.Services.GetService<IEgress>(), context.Logger);
            report = await verifier.VerifyAsync(RepoRoot(builder), context.CancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await task.FailAsync(error.Message, context.CancellationToken);
            throw;
        }

        var reportPath = CandidateReport.Write(RepoRoot(builder), report);
        if (!report.Passed)
        {
            await task.FailAsync(report.Summary, context.CancellationToken);
            throw new InvalidOperationException($"Candidate verification failed: {report.Summary} (report: {reportPath})");
        }

        await task.SucceedAsync($"{report.Summary} Report: {reportPath}", context.CancellationToken);
    }

    private static async Task<ExecuteCommandResult> RunVerifyCommandAsync(ExecuteCommandContext context)
    {
        var verifier = context.Services.GetService<CandidateVerifier>()
            ?? new CandidateVerifier(new ConfigurationBuilder().Build(), context.Services.GetService<ISovereignRelease>(), context.Services.GetService<IEgress>(), context.Logger);
        var report = await verifier.VerifyAsync(RepoRootFromOutput(), context.CancellationToken).ConfigureAwait(false);
        return report.Passed ? CommandResults.Success(report.Summary) : CommandResults.Failure(report.Summary);
    }

    private static string RepoRoot(IDistributedApplicationBuilder builder)
        => Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));

    private static string RepoRootFromOutput()
    {
        for (var cwd = new DirectoryInfo(AppContext.BaseDirectory); cwd is not null; cwd = cwd.Parent)
        {
            if (File.Exists(Path.Combine(cwd.FullName, "Intochat.OS.slnx")))
            {
                return cwd.FullName;
            }
        }

        return Directory.GetCurrentDirectory();
    }
}
