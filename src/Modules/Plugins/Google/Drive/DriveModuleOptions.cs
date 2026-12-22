using IntoChat.OS.Modules.Options;
using IntoChat.OS.Modules.Plugins.ConnectorKit;
using IntoChat.OS.Modules.Validation;

namespace IntoChat.OS.Modules.Google.Drive;

public sealed record DriveModuleOptions : IModuleOptions
{
    public Uri Endpoint { get; set; } = new("https://www.googleapis.com/drive/v3/");

    public void Validate() => ModuleValidation.ThrowIfInvalid(this, new DriveOptionsValidator());
}

internal sealed class DriveOptionsValidator : IModuleValidator<DriveModuleOptions>
{
    public ValidationIssue[] Validate(DriveModuleOptions value)
        => HttpsEndpoint.IsCleanBase(value.Endpoint, requireHttps: true, allowLoopbackHttp: true, directory: true)
            ? []
            : [new(nameof(value.Endpoint), "uri", "Use an HTTPS base endpoint ending in '/'; HTTP is allowed only for loopback tests.")];
}
