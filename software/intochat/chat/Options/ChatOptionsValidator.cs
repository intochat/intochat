using Microsoft.Extensions.Options;

namespace IntoChat.Software.Chat.Options;

internal sealed class ChatOptionsValidator : IValidateOptions<ChatOptions>
{
    public ValidateOptionsResult Validate(string? name, ChatOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.DefaultAgentHandle))
        {
            return ValidateOptionsResult.Fail("DefaultAgentHandle must not be empty.");
        }

        if (options.MaxRecentMessages is < 10 or > 10_000)
        {
            return ValidateOptionsResult.Fail("MaxRecentMessages must be between 10 and 10000.");
        }

        return ValidateOptionsResult.Success;
    }
}
