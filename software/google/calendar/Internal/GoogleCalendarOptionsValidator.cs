using Google.Software.Calendar.Contracts;
using Microsoft.Extensions.Options;

namespace Google.Software.Calendar.Internal;

public sealed class GoogleCalendarOptionsValidator : IValidateOptions<GoogleCalendarOptions>
{
    public ValidateOptionsResult Validate(string? name, GoogleCalendarOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ApiBaseUrl) || !Uri.TryCreate(options.ApiBaseUrl, UriKind.Absolute, out _))
        {
            return ValidateOptionsResult.Fail("Google Calendar ApiBaseUrl must be a valid absolute URI.");
        }

        if (options.MaxResultsPerPage is <= 0 or > 2500)
        {
            return ValidateOptionsResult.Fail("Google Calendar MaxResultsPerPage must be between 1 and 2500.");
        }

        return ValidateOptionsResult.Success;
    }
}
