using System.ComponentModel.DataAnnotations;
using IntoChat.Modules.Options;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.AI;

public sealed class AiRuntimeOptions : IModuleOptions
{
    public const string Section = "IntoChatOS:Modules:ai";

    public Uri? CloudComputeEndpoint { get; set; }
    public Uri? OllamaEndpoint { get; set; }
    [Range(1, 1024)] public int? MaxConcurrentRequests { get; set; }
    [Range(1, 3600)] public int? MaxExecutionSeconds { get; set; }
    [Range(1, 1_000_000)] public int? MaxOutputTokens { get; set; }
    public bool EnableSensitiveTelemetry { get; set; }
    public SystemOneOptions SystemOne { get; set; } = new();

    public void Validate() { }
}

[OptionsValidator]
internal sealed partial class AiRuntimeOptionsValidator : IValidateOptions<AiRuntimeOptions>;
