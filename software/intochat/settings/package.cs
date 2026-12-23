using System.Runtime.CompilerServices;
using System.Text;
using DigitalBrain.Engine;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.IntoChat.Settings;

[Signal("settings.preference.set")]
public sealed record UserPreferenceSetRequested(string Key, string Value) : Signal;

[Signal("settings.preference.updated")]
public sealed record UserPreferenceUpdated(string Key, string Value) : Signal;

[SoftwarePackage("intochat", "settings", "1.0.0")]
public sealed class SettingsPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "settings");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        Title = "IntoChat Settings",
        Description = "Native settings application for AI providers, local models, software overrides, and appearance.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        ProvidedCapabilities = ["settings@1"],
        Hosting = new SoftwareHosting(
            ResourceName: "settings",
            OptionsSection: "IntoChatOS:Modules:settings:Options"),
    };

    public static void Mount(ISoftwareContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = context
            .Neuron((brainId, sp) => new SettingsStateNeuron(new NeuronId(brainId, "software.settings", "default"), sp.GetService<ISoftwareStateProvider>()))
            .Synapse(WeightedSynapse.Pin<UserPreferenceSetRequested>(
                new SynapseId("syn.software.settings.set"),
                NeuronTarget.All,
                NeuronTarget.OfType("software.settings")));
    }

    private sealed class SettingsStateNeuron(NeuronId id, ISoftwareStateProvider? store) : INeuron
    {
        public NeuronId Id { get; } = id;

        public async IAsyncEnumerable<Signal> ProcessAsync(
            ReadOnlyMemory<Signal> signals,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            for (var i = 0; i < signals.Length; i++)
            {
                if (signals.Span[i] is not UserPreferenceSetRequested set) { continue; }
                if (store is not null)
                {
                    await store.WriteAsync(PackageId, $"prefs/{set.Key}", Encoding.UTF8.GetBytes(set.Value), ct);
                }

                yield return new UserPreferenceUpdated(set.Key, set.Value);
            }
        }
    }
}
