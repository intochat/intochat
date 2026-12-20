using System.Reflection;
using Xunit;

namespace DigitalBrain.Architecture.Tests.Unit;

public sealed class AuthoringSurfaceFacts
{
    private static readonly string[] Shipped =
    [
        "DigitalBrain",
        "DigitalBrain.Testing",
        "DigitalBrain.Runtime.Http",
    ];

    private static readonly HashSet<string> Bridges = new(StringComparer.Ordinal)
    {
        "DigitalBrain.Capabilities.Identity.BoundIdentity -> DigitalBrain.Access.ICallerAmbient",
        "DigitalBrain.Capabilities.Identity.BoundSessions -> DigitalBrain.Access.ICallerAmbient",
        "DigitalBrain.Capabilities.Connections.ConnectionNeuron`1 -> DigitalBrain.Neurons.IStateInspectable",
        "DigitalBrain.Capabilities.Connections.ConnectionNeuron`1 -> DigitalBrain.Neurons.Neuron`1",
        "DigitalBrain.Capabilities.Storage.IStorage -> DigitalBrain.Operations.OperationId",
        "DigitalBrain.Capabilities.Storage.StorageConfirmation -> DigitalBrain.Confirmation.ConfirmationPlan",
        "DigitalBrain.Capabilities.Storage.StorageWriteHandler -> DigitalBrain.Operations.IOperationHandler`1",
        "DigitalBrain.Capabilities.Storage.StorageWriteHandler -> DigitalBrain.Operations.IOperationNeuron",
        "DigitalBrain.Capabilities.Storage.StorageWriteHandler -> DigitalBrain.Operations.OperationApproval",
        "DigitalBrain.Capabilities.Storage.StorageWriteHandler -> DigitalBrain.Operations.OperationResult",
        "DigitalBrain.Capabilities.Storage.StorageWriteHandler -> DigitalBrain.Operations.OperationScope",
        "DigitalBrain.Capabilities.Storage.StorageWriteResult -> DigitalBrain.Operations.OperationId",
        "DigitalBrain.Capabilities.Storage.StorageWriteResult -> DigitalBrain.Operations.OperationResult",
        "DigitalBrain.Capabilities.Storage.StorageWriteRunner -> DigitalBrain.Confirmation.ConfirmationPlan",
        "DigitalBrain.Capabilities.Storage.StorageWriteRunner -> DigitalBrain.Operations.IOperation",
        "DigitalBrain.Capabilities.Storage.StorageWriteRunner -> DigitalBrain.Operations.OperationResult",
        "DigitalBrain.Capabilities.Storage.WritePlan -> DigitalBrain.Operations.OperationPlan",
        "DigitalBrain.IScreen -> DigitalBrain.Units.PublishedView",
        "DigitalBrain.NeuronId -> DigitalBrain.Identity.CompoundGrainKey",
        "DigitalBrain.Screen`1 -> DigitalBrain.Neurons.IStateInspectable",
        "DigitalBrain.Screen`1 -> DigitalBrain.Neurons.Neuron`1",
        "DigitalBrain.Screen`1 -> DigitalBrain.Units.PublishedView",
    };

    [Fact]
    public void APublicTypeInAnAuthoringNamespaceMentionsNoClosedDigitalBrainType()
    {
        var leaks = Shipped
            .Select(name => Assembly.Load(name))
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => Open(type.Namespace))
            .SelectMany(type => Signatures.Of(type, visibleOnly: true)
                .Where(mentioned => Closed(mentioned.Namespace))
                .Select(mentioned => $"{type.FullName} -> {mentioned.FullName}"))
            .Distinct()
            .Where(edge => !Bridges.Contains(edge))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(leaks.Count == 0, "Published-language types that mention a closed DigitalBrain type: " + string.Join(", ", leaks));
    }

    private static readonly HashSet<string> AuthoringNamespaces = new(StringComparer.Ordinal)
    {
        "DigitalBrain",
        "DigitalBrain.Rules",
        "DigitalBrain.Time",
        "DigitalBrain.UI",
        "DigitalBrain.Capabilities",
        "DigitalBrain.Capabilities.Compute",
        "DigitalBrain.Capabilities.Connections",
        "DigitalBrain.Capabilities.Http",
        "DigitalBrain.Capabilities.Identity",
        "DigitalBrain.Capabilities.Secrets",
        "DigitalBrain.Capabilities.Storage",
        "DigitalBrain.Capabilities.Tools",
    };

    private static bool Open(string? ns) => ns is not null && AuthoringNamespaces.Contains(ns);

    private static bool Closed(string? ns) => ns is not null && ns.StartsWith("DigitalBrain", StringComparison.Ordinal) && !Open(ns);
}
