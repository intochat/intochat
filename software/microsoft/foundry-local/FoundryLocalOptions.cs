using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Microsoft.Software.FoundryLocal;

public sealed class FoundryLocalOptions
{
    public bool Enabled { get; set; } = true;

    [Required]
    public string AppName { get; set; } = "IntoChatOS";

    [Required]
    public string DefaultModelAlias { get; set; } = "phi-4-mini";

    public bool PreferNpuOnBattery { get; set; } = true;

    public string? ModelCacheDirectory { get; set; }
}

[OptionsValidator]
public sealed partial class FoundryLocalOptionsValidator : IValidateOptions<FoundryLocalOptions>;
