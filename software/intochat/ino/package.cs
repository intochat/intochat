using System.Runtime.CompilerServices;
using System.Text;
using DigitalBrain.Engine;
using IntoChat.Software.IntoChat.Chat;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.IntoChat.Ino;

[Signal("ino.prompt")]
public sealed record InoPromptRequested(string ThreadId, string UserHandle, string Prompt) : Signal;

[Signal("ino.reply")]
public sealed record InoReplyReady(string ThreadId, string ReplyText) : Signal;

[SoftwarePackage("intochat", "ino", "1.0.0")]
public sealed class InoPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "ino");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        Title = "Ino Assistant",
        Description = "Built-in IntoChat assistant persona, constitutional self-model, and default cognitive synapses.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        Hosting = new SoftwareHosting(
            ResourceName: "ino",
            OptionsSection: "IntoChatOS:Modules:ino:Options"),
        Requires =
        [
            new SoftwareId("intochat", "chat"),
            new SoftwareId("intochat", "memory"),
        ],
    };

    public static void Mount(ISoftwareContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var target = new NeuronId(context.BrainId, "ino.persona", "main");
        _ = context
            .Neuron((brainId, sp) => new InoPersonaNeuron(new NeuronId(brainId, "ino.persona", "main"), sp.GetService<ISoftwareStateProvider>()))
            .Synapse(WeightedSynapse.Pin<InoPromptRequested>(new SynapseId("ino.prompt"), NeuronTarget.All, target));
    }

    private sealed class InoPersonaNeuron(NeuronId id, ISoftwareStateProvider? store) : INeuron
    {
        private int _turnCount;

        public NeuronId Id { get; } = id;

        public async IAsyncEnumerable<Signal> ProcessAsync(
            ReadOnlyMemory<Signal> signals,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            for (var i = 0; i < signals.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (signals.Span[i] is not InoPromptRequested req) { continue; }
                _turnCount++;
                var reply = $"Ino ({req.UserHandle}): acknowledged '{req.Prompt}'";
                if (store is not null)
                {
                    await store.WriteAsync(PackageId, $"turns/{req.ThreadId}/{_turnCount:D4}", Encoding.UTF8.GetBytes(reply), ct);
                }

                yield return new InoReplyReady(req.ThreadId, reply);
                yield return new ChatPostRequested(req.ThreadId, "ino", reply);
            }
        }
    }
}
