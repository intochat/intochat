using Microsoft.Extensions.Options;
using OnePassword.Software.Connect.Contracts;

namespace OnePassword.Software.Connect.Internal;

internal sealed class OnePasswordOptionsValidator : IValidateOptions<OnePasswordOptions>
{
    public ValidateOptionsResult Validate(string? name, OnePasswordOptions options)
        => !string.IsNullOrWhiteSpace(options.ConnectServerUrl) && Uri.TryCreate(options.ConnectServerUrl, UriKind.Absolute, out _)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("1Password ConnectServerUrl must be a valid absolute URI.");
}
