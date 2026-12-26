using Microsoft.Extensions.Options;

namespace Microsoft.Software.Orleans;

public sealed class OrleansOptions
{
    public string ClusterId { get; set; } = "intochat-local";
    public string ServiceId { get; set; } = "IntoChatOS";
    public bool DashboardEnabled { get; set; }
    public string DashboardBasePath { get; set; } = "/dashboard";
    public string? AdvertisedAddress { get; set; }
    public int SiloPort { get; set; } = 11111;
    public int GatewayPort { get; set; } = 30000;
}

internal sealed class OrleansOptionsValidator : IValidateOptions<OrleansOptions>
{
    public ValidateOptionsResult Validate(string? name, OrleansOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.ClusterId))
        {
            return ValidateOptionsResult.Fail("OrleansOptions.ClusterId must be non-empty.");
        }

        if (string.IsNullOrWhiteSpace(options.ServiceId))
        {
            return ValidateOptionsResult.Fail("OrleansOptions.ServiceId must be non-empty.");
        }

        if (options.SiloPort is < 1 or > 65535)
        {
            return ValidateOptionsResult.Fail("OrleansOptions.SiloPort must be between 1 and 65535.");
        }

        if (options.GatewayPort is < 1 or > 65535)
        {
            return ValidateOptionsResult.Fail("OrleansOptions.GatewayPort must be between 1 and 65535.");
        }

        return ValidateOptionsResult.Success;
    }
}