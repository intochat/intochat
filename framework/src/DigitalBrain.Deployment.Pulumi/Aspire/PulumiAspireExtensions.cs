#pragma warning disable ASPIREPIPELINES001
using Aspire.Hosting;
using Aspire.Hosting.Pipelines;
using Microsoft.Extensions.Logging;
using Pulumi.Automation;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Options controlling Aspire pipeline steps (<c>validate</c>, <c>pulumi-preview</c>, <c>pulumi-up</c>)
/// backed by <see cref="LocalWorkspace"/> and <see cref="DeploymentPreflightValidator"/>.
/// </summary>
public sealed record PulumiAspireOptions
{
    /// <summary>Pulumi project name passed to <see cref="InlineProgramArgs"/>.</summary>
    public required string ProjectName { get; init; }

    /// <summary>Pulumi stack / target environment name (e.g. <c>test</c>, <c>prod</c>).</summary>
    public required string StackName { get; init; }

    /// <summary>Optional working directory for the Pulumi Automation local workspace.</summary>
    public string? WorkDirectory { get; init; }

    /// <summary>Optional Azure Native location config written to the stack if set.</summary>
    public string? AzureLocation { get; init; }

    /// <summary>Optional preflight validation options evaluated by the <c>validate</c> pipeline step.</summary>
    public PreflightValidationOptions? PreflightOptions { get; init; }
}

/// <summary>
/// Extension methods wiring <c>validate</c>, <c>pulumi-preview</c>, and <c>pulumi-up</c> steps
/// into Aspire 17.1 <see cref="IDistributedApplicationBuilder.Pipeline"/> via <see cref="LocalWorkspace"/>.
/// </summary>
public static class PulumiAspireExtensions
{
    /// <summary>Pipeline step name for preflight validation.</summary>
    public const string ValidateStepName = "validate";

    /// <summary>Pipeline step name for Pulumi preview.</summary>
    public const string PreviewStepName = "pulumi-preview";

    /// <summary>Pipeline step name for Pulumi deployment (<c>up</c>).</summary>
    public const string UpStepName = "pulumi-up";

    /// <summary>
    /// Registers <c>validate</c>, <c>pulumi-preview</c>, and <c>pulumi-up</c> Aspire pipeline steps
    /// executing an inline Pulumi Automation program.
    /// </summary>
    public static IDistributedApplicationBuilder AddPulumiDeployment(
        this IDistributedApplicationBuilder builder,
        PulumiAspireOptions options,
        Func<PipelineStepContext, PulumiFn> programFactory)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(programFactory);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ProjectName);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.StackName);

        builder.Pipeline.AddStep(ValidateStepName, async context =>
        {
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Validating deployment preflight requirements for '{options.StackName}'",
                context.CancellationToken);

            var preflight = options.PreflightOptions ?? new PreflightValidationOptions
            {
                Environment = options.StackName,
                Variables = ReadProcessVariables(),
            };

            var result = DeploymentPreflightValidator.Validate(preflight);
            if (!result.IsValid)
            {
                context.ReportingStep.Log(LogLevel.Error, new MarkdownString(result.MarkdownReport));
                await task.FailAsync(new MarkdownString(result.MarkdownReport), context.CancellationToken);
                throw new InvalidOperationException(result.SummaryMessage);
            }

            await task.SucceedAsync(result.SummaryMessage, context.CancellationToken);
        });

        builder.Pipeline.AddStep(PreviewStepName, async context =>
        {
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Running Pulumi preview for stack '{options.StackName}'",
                context.CancellationToken);

            using var stack = await SelectInlineStackAsync(options, programFactory(context), context.CancellationToken);
            var preview = await stack.PreviewAsync(
                new PreviewOptions
                {
                    OnStandardOutput = line => context.ReportingStep.Log(LogLevel.Information, line),
                    OnStandardError = line => context.ReportingStep.Log(LogLevel.Warning, line),
                },
                context.CancellationToken);

            var summary = string.Join(
                ", ",
                preview.ChangeSummary.Select(static kvp => $"{kvp.Key}:{kvp.Value}"));
            await task.SucceedAsync(
                string.IsNullOrEmpty(summary) ? "Pulumi preview completed (no changes)." : $"Pulumi preview completed ({summary}).",
                context.CancellationToken);
        }, dependsOn: ValidateStepName);

        builder.Pipeline.AddStep(UpStepName, async context =>
        {
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Running Pulumi up for stack '{options.StackName}'",
                context.CancellationToken);

            using var stack = await SelectInlineStackAsync(options, programFactory(context), context.CancellationToken);
            var up = await stack.UpAsync(
                new UpOptions
                {
                    OnStandardOutput = line => context.ReportingStep.Log(LogLevel.Information, line),
                    OnStandardError = line => context.ReportingStep.Log(LogLevel.Warning, line),
                },
                context.CancellationToken);

            await task.SucceedAsync(
                $"Pulumi up completed with status '{up.Summary.Result}'.",
                context.CancellationToken);
        }, dependsOn: ValidateStepName);

        return builder;
    }

    /// <summary>
    /// Registers <c>validate</c>, <c>pulumi-preview</c>, and <c>pulumi-up</c> Aspire pipeline steps
    /// using a parameterless resource-declaration delegate.
    /// </summary>
    public static IDistributedApplicationBuilder AddPulumiDeployment(
        this IDistributedApplicationBuilder builder,
        PulumiAspireOptions options,
        Func<IDictionary<string, object?>> program)
    {
        ArgumentNullException.ThrowIfNull(program);
        return builder.AddPulumiDeployment(options, _ => PulumiFn.Create(program));
    }

    private static async Task<WorkspaceStack> SelectInlineStackAsync(
        PulumiAspireOptions options,
        PulumiFn program,
        CancellationToken cancellationToken)
    {
        InlineProgramArgs args;
        if (!string.IsNullOrWhiteSpace(options.WorkDirectory))
        {
            Directory.CreateDirectory(options.WorkDirectory);
            args = new InlineProgramArgs(options.ProjectName, options.StackName, program)
            {
                WorkDir = options.WorkDirectory,
            };
        }
        else
        {
            args = new InlineProgramArgs(options.ProjectName, options.StackName, program);
        }

        var stack = await LocalWorkspace.CreateOrSelectStackAsync(args, cancellationToken);
        if (!string.IsNullOrWhiteSpace(options.AzureLocation))
        {
            await stack.SetConfigAsync(
                "azure-native:location",
                new ConfigValue(options.AzureLocation),
                cancellationToken: cancellationToken);
        }

        return stack;
    }

    private static Dictionary<string, string?> ReadProcessVariables()
    {
        var dict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key)
            {
                dict[key] = entry.Value as string;
            }
        }

        return dict;
    }
}
