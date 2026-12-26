using ClickHouse.Software.ClickHouse.Contracts;
using Microsoft.Extensions.Options;

namespace ClickHouse.Software.ClickHouse.Internal;

internal sealed class ClickHouseOptionsValidator : IValidateOptions<ClickHouseOptions>
{
    public ValidateOptionsResult Validate(string? name, ClickHouseOptions options)
        => !string.IsNullOrWhiteSpace(options.EndpointUrl) && Uri.TryCreate(options.EndpointUrl, UriKind.Absolute, out _)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("ClickHouse EndpointUrl must be a valid absolute URI.");
}
