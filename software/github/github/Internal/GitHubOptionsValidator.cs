using GitHub.Software.GitHub.Contracts;
using Microsoft.Extensions.Options;

namespace GitHub.Software.GitHub.Internal;

internal sealed class GitHubOptionsValidator : IValidateOptions<GitHubOptions>
{
    public ValidateOptionsResult Validate(string? name, GitHubOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ApiBaseUrl) || !Uri.TryCreate(options.ApiBaseUrl, UriKind.Absolute, out _))
        {
            return ValidateOptionsResult.Fail("GitHub ApiBaseUrl must be a valid absolute URI.");
        }

        return ValidateOptionsResult.Success;
    }
}
