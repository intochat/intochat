using IntoChat.Modules.Configuration;
using IntoChat.Modules.Options;

namespace IntoChat.Modules.Time;

public static class TimeHosting
{
    public const string ModuleName = "time";

    public static string MinimumReminderPeriodKey =>
        ModuleConfiguration.ModuleOptionsSection(new ModuleId(ModuleName)) + ":" + nameof(TimeModuleOptions.MinimumReminderPeriod);
}

public sealed class TimeModuleOptions : IModuleOptions
{
    public TimeSpan? MinimumReminderPeriod { get; set; }

    public TimeSpan? MinimumTimerPeriod { get; set; }

    public bool PauseTimers { get; set; }

    public void Validate() { }
}
