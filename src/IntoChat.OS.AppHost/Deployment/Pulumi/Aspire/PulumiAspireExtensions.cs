using System.Diagnostics.CodeAnalysis;
using Aspire.Hosting;
using Aspire.Hosting.Pipelines;
using Microsoft.Extensions.Logging;
using Pulumi.Automation;

namespace DigitalBrain.Deployment.Pulumi;

public sealed record PulumiAspireOptions
{
    public required string ProjectName { get; init; }
    public required string StackName { get; init; }
    public string? WorkDirectory { get; init; }
    public string? AzureLocation { get; init; }
    public PreflightValidationOptions? PreflightOptions { get; init; }
}

[SuppressMessage("Experimental", "ASPIREPIPELINES001", Justification = "Aspire 17.1 pipeline step integration.")]
public static class PulumiAspireExtensions
{
    public const string ValidateStepName = "validate";
    public const string PreviewStepName = "pulumi-preview";
    public const string UpStepName = "pulumi-up";

    public static IDistributedApplicationBuilder AddPulumiDeployment(this IDistributedApplicationBuilder builder, PulumiAspireOptions options, Func<PipelineStepContext, PulumiFn> programFactory)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(programFactory);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ProjectName);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.StackName);

        builder.Pipeline.AddStep(ValidateStepName, ctx => RunValidateAsync(options, ctx));
        builder.Pipeline.AddStep(PreviewStepName, ctx => RunPreviewAsync(options, programFactory, ctx), dependsOn: ValidateStepName);
        builder.Pipeline.AddStep(UpStepName, ctx => RunUpAsync(options, programFactory, ctx), dependsOn: ValidateStepName);
        return builder;
    }

    public static IDistributedApplicationBuilder AddPulumiDeployment(this IDistributedApplicationBuilder builder, PulumiAspireOptions options, Func<IDictionary<string, object?>> program)
    {
        ArgumentNullException.ThrowIfNull(program);
        return builder.AddPulumiDeployment(options, _ => PulumiFn.Create(program));
    }

    private static async Task RunValidateAsync(PulumiAspireOptions options, PipelineStepContext context)
    {
        await using var task = await context.ReportingStep.CreateTaskAsync($"Validating deployment preflight requirements for '{options.StackName}'", context.CancellationToken);
        var preflight = options.PreflightOptions ?? new PreflightValidationOptions { Environment = options.StackName, Variables = ReadProcessVariables() };
        var result = DeploymentPreflightValidator.Validate(preflight);
        if (!result.IsValid)
        {
            context.ReportingStep.Log(LogLevel.Error, new MarkdownString(result.MarkdownReport));
            await task.FailAsync(new MarkdownString(result.MarkdownReport), context.CancellationToken);
            throw new InvalidOperationException(result.SummaryMessage);
        }
        await task.SucceedAsync(result.SummaryMessage, context.CancellationToken);
    }

    private static async Task RunPreviewAsync(PulumiAspireOptions options, Func<PipelineStepContext, PulumiFn> programFactory, PipelineStepContext context)
    {
        await using var task = await context.ReportingStep.CreateTaskAsync($"Running Pulumi preview for stack '{options.StackName}'", context.CancellationToken);
        using var stack = await SelectInlineStackAsync(options, programFactory(context), context.CancellationToken);
        var preview = await stack.PreviewAsync(new PreviewOptions
        {
            OnStandardOutput = line => context.ReportingStep.Log(LogLevel.Information, line),
            OnStandardError = line => context.ReportingStep.Log(LogLevel.Warning, line),
        }, context.CancellationToken);
        var summary = string.Join(", ", preview.ChangeSummary.Select(static kvp => $"{kvp.Key}:{kvp.Value}"));
        await task.SucceedAsync(string.IsNullOrEmpty(summary) ? "Pulumi preview completed (no changes)." : $"Pulumi preview completed ({summary}).", context.CancellationToken);
    }

    private static async Task RunUpAsync(PulumiAspireOptions options, Func<PipelineStepContext, PulumiFn> programFactory, PipelineStepContext context)
    {
        await using var task = await context.ReportingStep.CreateTaskAsync($"Running Pulumi up for stack '{options.StackName}'", context.CancellationToken);
        using var stack = await SelectInlineStackAsync(options, programFactory(context), context.CancellationToken);
        var up = await stack.UpAsync(new UpOptions
        {
            OnStandardOutput = line => context.ReportingStep.Log(LogLevel.Information, line),
            OnStandardError = line => context.ReportingStep.Log(LogLevel.Warning, line),
        }, context.CancellationToken);
        await task.SucceedAsync($"Pulumi up completed with status '{up.Summary.Result}'.", context.CancellationToken);
    }

    private static async Task<WorkspaceStack> SelectInlineStackAsync(PulumiAspireOptions options, PulumiFn program, CancellationToken cancellationToken)
    {
        InlineProgramArgs args;
        if (!string.IsNullOrWhiteSpace(options.WorkDirectory))
        {
            Directory.CreateDirectory(options.WorkDirectory);
            args = new InlineProgramArgs(options.ProjectName, options.StackName, program) { WorkDir = options.WorkDirectory };
        }
        else
        {
            args = new InlineProgramArgs(options.ProjectName, options.StackName, program);
        }
        var stack = await LocalWorkspace.CreateOrSelectStackAsync(args, cancellationToken);
        if (!string.IsNullOrWhiteSpace(options.AzureLocation))
        {
            await stack.SetConfigAsync("azure-native:location", new ConfigValue(options.AzureLocation), cancellationToken: cancellationToken);
        }
        return stack;
    }

    private static Dictionary<string, string?> ReadProcessVariables()
    {
        var dict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key) { dict[key] = entry.Value as string; }
        }
        return dict;
    }
}
