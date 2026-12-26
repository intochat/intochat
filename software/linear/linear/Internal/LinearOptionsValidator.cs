using Linear.Software.Linear.Contracts;
using Microsoft.Extensions.Options;

namespace Linear.Software.Linear.Internal;

internal sealed class LinearOptionsValidator : IValidateOptions<LinearOptions>
{
    public ValidateOptionsResult Validate(string? name, LinearOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.GraphQlEndpoint) || !Uri.TryCreate(options.GraphQlEndpoint, UriKind.Absolute, out _))
        {
            return ValidateOptionsResult.Fail("Linear GraphQlEndpoint must be a valid absolute URI.");
        }

        return ValidateOptionsResult.Success;
    }
}
