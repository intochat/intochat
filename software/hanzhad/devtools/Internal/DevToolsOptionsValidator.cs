using Hanzhad.Software.DevTools.Contracts;
using Microsoft.Extensions.Options;

namespace Hanzhad.Software.DevTools.Internal;

internal sealed class DevToolsOptionsValidator : IValidateOptions<DevToolsOptions>
{
    public ValidateOptionsResult Validate(string? name, DevToolsOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.CiRunnersEndpoint) || !Uri.TryCreate(options.CiRunnersEndpoint, UriKind.Absolute, out _))
        {
            return ValidateOptionsResult.Fail("DevTools CiRunnersEndpoint must be a valid absolute URI.");
        }

        if (options.InitialWarmSlots < 0)
        {
            return ValidateOptionsResult.Fail("DevTools InitialWarmSlots must be non-negative.");
        }

        return ValidateOptionsResult.Success;
    }
}
