using DigitalBrain.Modules.Options;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Host.Modules;

public interface ILicenseCheck
{
    LicenseResult Check(ModuleId module, LicenseContext context);
}

public sealed record LicenseContext(IConfiguration Configuration, string Product);

public sealed record LicenseResult(bool Valid, string? Holder, DateTimeOffset? Expires, string? Reason);
