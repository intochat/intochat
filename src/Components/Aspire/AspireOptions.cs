using DigitalBrain.Modules.Options;

namespace IntoChat.Aspire;

public sealed class AspireOptions : IModuleOptions
{
    public TimeSpan CommandConfirmationExpiry { get; set; } = TimeSpan.FromMinutes(5);
    public string[] PersonOnlyCommands { get; set; } = ["reset-state", "open-devui", "open-orleans-dashboard", "open-relate-dashboard"];
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromMinutes(2);

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(CommandConfirmationExpiry, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(CommandConfirmationExpiry, TimeSpan.FromDays(7));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(CommandTimeout, TimeSpan.Zero);
    }
}
