using IntoChat.Software.Cloud.Contracts;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Cloud.Internal;

internal sealed class CloudOptionsValidator : IValidateOptions<CloudOptions>
{
    public ValidateOptionsResult Validate(string? name, CloudOptions options)
        => !string.IsNullOrWhiteSpace(options.CloudEndpoint) && Uri.TryCreate(options.CloudEndpoint, UriKind.Absolute, out _)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("Cloud CloudEndpoint must be a valid absolute URI.");
}
