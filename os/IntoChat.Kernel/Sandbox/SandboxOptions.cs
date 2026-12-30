using System.ComponentModel.DataAnnotations;

namespace IntoChat.Kernel.Sandbox;

public sealed class SandboxOptions
{
    public const string SectionName = "sandbox";

    public string? Url { get; set; }
    public string? SkillVerifierUrl { get; set; }
    public string? EnrollKey { get; set; }
    public string? TokenSigningMaterial { get; set; }
    public string? KernelCallbackUrl { get; set; }
    public string? EdgeUnixSocketPath { get; set; }
    public string? UnitHostAssemblyPath { get; set; }
    public bool AllowLoopbackKernelCallback { get; set; }
    public bool EnableLocalSandbox { get; set; } = true;
    public bool RequireOsIsolation { get; set; } = true;
    public string? LinuxSandboxWrapperPath { get; set; }

    [Range(1, 1440)]
    public int TokenTtlMinutes { get; set; } = 30;

    public void Validate()
    {
        if (TokenTtlMinutes is < 1 or > 1440)
        {
            throw new ArgumentOutOfRangeException(nameof(TokenTtlMinutes), TokenTtlMinutes, "TokenTtlMinutes must be between 1 and 1440.");
        }
    }
}
