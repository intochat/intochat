using IntoChat.Software;

namespace IntoChat.Software.IntoChat.Tasks;

[SoftwarePackage("intochat", "tasks", "1.0.0")]
public sealed class TasksPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "tasks"), "1.0.0")
    {
        Title = "IntoChat Tasks",
        Description = "Declarative IntoChat.UI Kanban and QueryTable task board bound to chat signals.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        ProvidesNeuronAliases = ["ITasksBoard"],
        Scripts = ["scripts/tasks-app.cs"],
    };
}
