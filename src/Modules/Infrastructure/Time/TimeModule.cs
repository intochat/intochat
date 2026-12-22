using System.Reflection;
using IntoChat.OS.Modules;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Options;

namespace IntoChat.OS.Modules.Time;

[Module(ModuleName)]
public sealed class TimeModule : IntoChat.OS.Modules.Module
{
    internal const string ModuleName = "time";

    public static Assembly? Contracts => typeof(Reminders.IReminder).Assembly;

    public static string MinimumReminderPeriodKey =>
        ModuleConfiguration.ModuleOptionsSection(new ModuleId(ModuleName)) + ":" + nameof(TimeModuleOptions.MinimumReminderPeriod);

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [Need.Reminders],
        Settings: [Setting.Of<TimeModuleOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId(ModuleName)))],
        Secrets: []);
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
