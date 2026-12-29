using Microsoft.Extensions.Options;
using Zaneris.Software.Passenger.Contracts;

namespace Zaneris.Software.Passenger.Internal;

internal sealed class PassengerOptionsValidator : IValidateOptions<PassengerOptions>
{
    public ValidateOptionsResult Validate(string? name, PassengerOptions options)
        => !string.IsNullOrWhiteSpace(options.DefaultWorkspaceRoot)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("Passenger DefaultWorkspaceRoot must not be empty.");
}
