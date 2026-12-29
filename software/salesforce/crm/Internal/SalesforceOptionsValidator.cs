using Microsoft.Extensions.Options;
using Salesforce.Software.Crm.Contracts;

namespace Salesforce.Software.Crm.Internal;

internal sealed class SalesforceOptionsValidator : IValidateOptions<SalesforceOptions>
{
    public ValidateOptionsResult Validate(string? name, SalesforceOptions options)
        => !string.IsNullOrWhiteSpace(options.InstanceUrl) && Uri.TryCreate(options.InstanceUrl, UriKind.Absolute, out _)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("Salesforce InstanceUrl must be a valid absolute URI.");
}
