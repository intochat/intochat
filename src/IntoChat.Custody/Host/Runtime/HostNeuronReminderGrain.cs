using System.Globalization;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Neurons;
using DigitalBrain.Runtime.Orleans.Placement;
using DigitalBrain.Runtime.Orleans.Serialization;
using IntoChat.Kernel;

namespace IntoChat.Host.Runtime;

[Alias("host.neuron-reminder-grain")]
internal interface IHostNeuronReminderGrain : IGrainWithStringKey
{
    Task StartAsync(string name, TimeSpan due, TimeSpan period);
    Task StopAsync(string name);
    Task<string[]> NamesAsync();
}

[BrainAffinePlacement]
[GrainType("host.neuron-reminder")]
internal sealed class HostNeuronReminderGrain(
    IGrainFactory grainFactory,
    OrleansJsonCodec codec,
    ISignalStream? signalStream = null,
    IHeldSynapses? heldSynapses = null) : Grain, IHostNeuronReminderGrain, IRemindable
{
    public async Task StartAsync(string name, TimeSpan due, TimeSpan period)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _ = await this.RegisterOrUpdateReminder(name, due, period);
    }

    public async Task StopAsync(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (await this.GetReminder(name) is { } reminder)
        {
            await this.UnregisterReminder(reminder);
        }
    }

    public async Task<string[]> NamesAsync()
    {
        var reminders = await this.GetReminders();
        var result = new string[reminders.Count];
        for (var i = 0; i < reminders.Count; i++)
        {
            result[i] = reminders[i].ReminderName;
        }
        return result;
    }

    public async Task ReceiveReminder(string reminderName, global::Orleans.Runtime.TickStatus status)
    {
        var rawId = this.GetPrimaryKeyString();
        var target = NeuronId.Parse(rawId, CultureInfo.InvariantCulture);
        var encoded = codec.EncodeSignal(new OsNeuronReminderSignal(reminderName));
        var grain = grainFactory.GetGrain<INeuronActivationGrain>(rawId);
        var emitted = await grain.ExecuteAsync([encoded], CancellationToken.None);
        for (var i = 0; i < emitted.Length; i++)
        {
            var decoded = codec.DecodeSignal(emitted[i]);
            var impulse = new Impulse<Signal>(CauseId.New(), target, decoded);
            if (heldSynapses is HostInMemoryHeldSynapses held) { held.Record(target.Brain, impulse); }
            if (signalStream is not null)
            {
                await signalStream.PublishAsync(target.Brain, impulse, CancellationToken.None);
            }
        }
    }
}
