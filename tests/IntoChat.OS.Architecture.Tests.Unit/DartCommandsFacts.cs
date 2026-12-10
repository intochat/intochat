using DigitalBrain.UI;
using static IntoChat.OS.Architecture.Tests.Unit.NodeSchema;

namespace IntoChat.OS.Architecture.Tests.Unit;

// One typed Dart sender per control neuron command: act<Kind><Command>(ctx, address, <args>) posts the command to that neuron.
// The file on disk must be what this generator writes; INTOCHAT_REGENERATE_DART=1 rewrites it instead.
public sealed class DartCommandsFacts
{
    private static readonly string Target = Path.Combine(Repository.Root, "ui", "lib", "s" + "rc", "generated", "node_commands.dart");

    [Fact]
    public void TheDartCommandSendersAreGenerated()
        => NodeSchema.CheckOrRegenerate(Target, NodeSchema.GenerateCommands(), nameof(TheDartCommandSendersAreGenerated));
}
