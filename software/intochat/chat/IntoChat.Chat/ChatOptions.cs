using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace IntoChat.Chat;

public sealed class ChatOptions
{
    [Required]
    public string DefaultAgentHandle { get; set; } = "ino";

    [Range(1, 10_000)]
    public int MaxHistoryMessages { get; set; } = 500;

    public bool EnableE2eeRooms { get; set; } = true;
}

[OptionsValidator]
public sealed partial class ChatOptionsValidator : IValidateOptions<ChatOptions>;
