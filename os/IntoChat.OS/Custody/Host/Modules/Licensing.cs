using IntoChat.Software;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Host.Modules;

public interface ILicenseCheck
{
    LicenseResult Check(SoftwareId module, LicenseContext context);
}

public sealed record LicenseContext(IConfiguration Configuration, string Product);

public sealed record LicenseResult(bool Valid, string? Holder, DateTimeOffset? Expires, string? Reason);
