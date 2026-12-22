using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Options;

namespace IntoChat.OS.Modules.Time;

public static class TimeHosting
{
    public const string ModuleName = "time";

    public static string MinimumReminderPeriodKey =>
        ModuleConfiguration.ModuleOptionsSection(new ModuleId(ModuleName)) + ":" + nameof(TimeModuleOptions.MinimumReminderPeriod);
}

public sealed class TimeModuleOptions : IModuleOptions
{
    [Setting]
    public TimeSpan? MinimumReminderPeriod { get; set; }

    [Setting]
    public TimeSpan? MinimumTimerPeriod { get; set; }

    [Setting]
    public bool PauseTimers { get; set; }

    public void Validate() { }
}
