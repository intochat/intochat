using DigitalBrain.Engine;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.IntoChat.Tasks;

[SoftwarePackage("intochat", "tasks", "1.0.0")]
public sealed class TasksPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "tasks");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        Title = "IntoChat Tasks",
        Description = "Declarative IntoChat.UI Kanban and QueryTable task board bound to chat signals.",
        Category = global::IntoChat.Sdk.Wire.SoftwareCategory.App,
        Delivery = global::IntoChat.Sdk.Wire.SoftwareDeliveryKind.WasiModule,
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        RequiredCapabilities = ["storage.state"],
        Scripts = ["scripts/tasks-app.cs"],
    };

    public static void Mount(ISoftwareContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var target = new NeuronId(context.BrainId, "tasks.board", "main");
        _ = context.Neuron((brainId, sp) => new TasksBoardNeuron(new NeuronId(brainId, "tasks.board", "main"), sp.GetService<ISoftwareStateProvider>()))
            .Synapse(WeightedSynapse.Pin<TaskMoved>(new SynapseId("tasks.move"), NeuronTarget.All, target));
    }
}
