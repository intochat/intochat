using Microsoft.Extensions.Options;

namespace IntoChat.Gmail.Internal;

internal sealed class GmailOptionsValidator : IValidateOptions<GmailOptions>
{
    public ValidateOptionsResult Validate(string? name, GmailOptions options)
        => !string.IsNullOrWhiteSpace(options.ApiBaseUrl) && Uri.TryCreate(options.ApiBaseUrl, UriKind.Absolute, out _)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("Gmail ApiBaseUrl must be a valid absolute URI.");
}
