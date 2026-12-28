using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Apple.Software.Mlx;

public sealed class AppleMlxOptions
{
    public bool Enabled { get; set; } = true;

    [Required]
    public Uri SidecarEndpoint { get; set; } = new("http://127.0.0.1:11439/");

    [Required]
    public string SidecarBinaryName { get; set; } = "intochat-mlx-voice";

    public long MinUnifiedMemoryBytes { get; set; } = 16L * 1024 * 1024 * 1024;

    public bool EnableCaramel2VoicePack { get; set; } = true;
}

[OptionsValidator]
public sealed partial class AppleMlxOptionsValidator : IValidateOptions<AppleMlxOptions>;
