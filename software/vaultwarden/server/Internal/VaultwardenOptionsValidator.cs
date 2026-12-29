using Microsoft.Extensions.Options;
using Vaultwarden.Software.Server.Contracts;

namespace Vaultwarden.Software.Server.Internal;

internal sealed class VaultwardenOptionsValidator : IValidateOptions<VaultwardenOptions>
{
    public ValidateOptionsResult Validate(string? name, VaultwardenOptions options)
        => !string.IsNullOrWhiteSpace(options.ServerUrl) && Uri.TryCreate(options.ServerUrl, UriKind.Absolute, out _)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("Vaultwarden ServerUrl must be a valid absolute URI.");
}
