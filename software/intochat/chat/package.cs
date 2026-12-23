using System.Runtime.CompilerServices;
using System.Text;
using DigitalBrain.Engine;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.IntoChat.Chat;

[Signal("chat.post-message")]
public sealed record ChatPostRequested(string ThreadId, string Author, string Body) : Signal;

[Signal("chat.message-committed")]
public sealed record ChatMessageCommitted(string ThreadId, string Author, string Body, int ThreadMessageCount) : Signal;

[SoftwarePackage("intochat", "chat", "1.0.0")]
public sealed class ChatPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "chat");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        Title = "IntoChat Chat",
        Description = "Primary conversation threads, message history, and chat workspace portal.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        ProvidedCapabilities = ["chat@1"],
        Hosting = new SoftwareHosting(
            ResourceName: "chat",
            OptionsSection: "IntoChatOS:Modules:chat:Options"),
    };

    public static void Mount(ISoftwareContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = context
            .Neuron((brainId, sp) => new ChatThreadNeuron(new NeuronId(brainId, "software.chat", "default"), sp.GetService<ISoftwareStateProvider>()))
            .Synapse(WeightedSynapse.Pin<ChatPostRequested>(
                new SynapseId("syn.software.chat.post"),
                NeuronTarget.All,
                NeuronTarget.OfType("software.chat")));
    }

    private sealed class ChatThreadNeuron(NeuronId id, ISoftwareStateProvider? store) : INeuron
    {
        private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

        public NeuronId Id { get; } = id;

        public async IAsyncEnumerable<Signal> ProcessAsync(
            ReadOnlyMemory<Signal> signals,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            for (var i = 0; i < signals.Length; i++)
            {
                if (signals.Span[i] is not ChatPostRequested post) { continue; }
                var count = _counts.TryGetValue(post.ThreadId, out var prev) ? prev + 1 : 1;
                _counts[post.ThreadId] = count;
                if (store is not null)
                {
                    await store.WriteAsync(
                        PackageId,
                        $"threads/{post.ThreadId}/{count:D4}",
                        Encoding.UTF8.GetBytes($"{post.Author}:{post.Body}"),
                        ct);
                }

                yield return new ChatMessageCommitted(post.ThreadId, post.Author, post.Body, count);
            }
        }
    }
}
