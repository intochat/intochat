using IntoChat.Software;

namespace IntoChat.Host.Modules;

public enum ModuleState { Active, Unlicensed, Disabled }

public sealed record ModuleStatus(SoftwareId Module, ModuleState State, string? Reason);
