using Google.Software.Gmail.Contracts;
using Microsoft.Extensions.Options;

namespace Google.Software.Gmail.Internal;

internal sealed class GmailOptionsValidator : IValidateOptions<GmailOptions>
{
    public ValidateOptionsResult Validate(string? name, GmailOptions options)
        => !string.IsNullOrWhiteSpace(options.ApiBaseUrl) && Uri.TryCreate(options.ApiBaseUrl, UriKind.Absolute, out _)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("Gmail ApiBaseUrl must be a valid absolute URI.");
}
