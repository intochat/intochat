using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace IntoChat.ShellApps;

public sealed class ShellAppsOptions
{
    [Range(1, 256)]
    public int MaxMountedBehaviors { get; set; } = 32;

    [Range(1, 200)]
    public int DefaultGalleryPageSize { get; set; } = 24;

    public bool EnableBrowser { get; set; } = true;

    public bool EnableCalls { get; set; } = true;
}

[OptionsValidator]
public sealed partial class ShellAppsOptionsValidator : IValidateOptions<ShellAppsOptions>;
