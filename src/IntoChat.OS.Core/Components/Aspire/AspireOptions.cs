using DigitalBrain.Modules.Options;

namespace IntoChat.Aspire;

public sealed class AspireOptions : IModuleOptions
{
    // How long a command asked by a caller who is not a person waits for the person's answer before it expires.
    public TimeSpan CommandConfirmationExpiry { get; set; } = TimeSpan.FromMinutes(5);

    // Commands that a non-person may never request (refused as "person-only" with no confirmation card created).
    // open-devui, open-orleans-dashboard, and open-relate-dashboard show a single-use sign-in link (KernelPageCommands); only a person runs them.
    public string[] PersonOnlyCommands { get; set; } = ["reset-state", "open-devui", "open-orleans-dashboard", "open-relate-dashboard"];

    // Bounded wait for a command executed on the AppHost bridge.
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromMinutes(2);

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(CommandConfirmationExpiry, TimeSpan.Zero);
        // The framework caps a plan that needs a person at seven days; a longer value would be capped silently, so it is refused.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(CommandConfirmationExpiry, TimeSpan.FromDays(7));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(CommandTimeout, TimeSpan.Zero);
    }
}
