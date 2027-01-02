using System.ComponentModel.DataAnnotations;
using IntoChat.Sdk.AI.Manifests;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Assistant.Contracts;

public sealed class AssistantOptions
{
    public Uri? IntoChatEndpoint { get; set; }
    public string IntoChatFastModel { get; set; } = "gemini-2.5-flash";
    public string IntoChatMediumModel { get; set; } = "deepseek-v4-flash";
    public string IntoChatDeepModel { get; set; } = "gemini-2.5-pro";
    public string IntoChatUncensoredModel { get; set; } = "muse-glimmer-1.5-uncensored";
    public string IntoChatVisionModel { get; set; } = "muse-glimmer-1.5-uncensored";
    public string IntoChatImageModel { get; set; } = "flux-schnell";
    public bool PreferPrivateIntoChatServer { get; set; } = true;
    public Uri? CloudComputeEndpoint { get; set; }
    public Uri? OllamaEndpoint { get; set; }
    public Uri? OpenAiEndpoint { get; set; }

    /// <summary>
    /// Lists and runs the command-line providers (Antigravity). These tools use the subscription of the
    /// person who is signed in on this machine, so a shared server turns them off.
    /// </summary>
    public bool EnableCommandLineProviders { get; set; } = true;

    [Range(1, 1024)]
    public int MaxConcurrentRequests { get; set; } = 32;

    [Range(1, 3600)]
    public int MaxExecutionSeconds { get; set; } = 120;

    [Range(1, 1_000_000)]
    public int MaxOutputTokens { get; set; } = 8192;

    public bool EnableSensitiveTelemetry { get; set; }
    public bool EnableSystemOneFastPath { get; set; } = true;

    [Range(0.0, 1.0)]
    public double SystemOneConfidenceThreshold { get; set; } = 0.85;

    [Range(1, 64)]
    public int MaxWokenZettels { get; set; } = 8;

    public bool PreferApacheOnly { get; set; }

    public string? ModelCacheDirectory { get; set; }

    public Uri? ArtifactMirrorBaseUri { get; set; }

    public AiEnterprisePolicy EnterprisePolicy { get; set; } = new();

    public AiEnterprisePolicy GetEffectiveEnterprisePolicy()
    {
        var src = EnterprisePolicy ?? new AiEnterprisePolicy();
        return new AiEnterprisePolicy
        {
            Enabled = src.Enabled,
            PreferApacheOnly = PreferApacheOnly || src.PreferApacheOnly,
            DisallowUncensoredModels = src.DisallowUncensoredModels,
            AllowedProviders = src.AllowedProviders ?? [],
            AllowedModels = src.AllowedModels ?? [],
            AllowedCommands = src.AllowedCommands ?? [],
        };
    }
}

internal sealed class AssistantOptionsValidator : IValidateOptions<AssistantOptions>
{
    public ValidateOptionsResult Validate(string? name, AssistantOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.MaxConcurrentRequests is < 1 or > 1024)
        {
            return ValidateOptionsResult.Fail("MaxConcurrentRequests must be between 1 and 1024.");
        }

        if (options.MaxExecutionSeconds is < 1 or > 3600)
        {
            return ValidateOptionsResult.Fail("MaxExecutionSeconds must be between 1 and 3600.");
        }

        if (options.MaxOutputTokens is < 1 or > 1_000_000)
        {
            return ValidateOptionsResult.Fail("MaxOutputTokens must be between 1 and 1000000.");
        }

        if (options.SystemOneConfidenceThreshold is < 0.0 or > 1.0)
        {
            return ValidateOptionsResult.Fail("SystemOneConfidenceThreshold must be between 0.0 and 1.0.");
        }

        if (options.MaxWokenZettels is < 1 or > 64)
        {
            return ValidateOptionsResult.Fail("MaxWokenZettels must be between 1 and 64.");
        }

        return ValidateOptionsResult.Success;
    }
}
