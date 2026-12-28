using Microsoft.Extensions.Options;
using Microsoft.Software.Aspire.Contracts;

namespace Microsoft.Software.Aspire.Internal;

public sealed class AspireOptionsValidator : IValidateOptions<AspireOptions>
{
    public ValidateOptionsResult Validate(string? name, AspireOptions options)
        => options.PollIntervalSeconds is >= 2 and <= 3600
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("PollIntervalSeconds must be between 2 and 3600.");
}
