namespace DigitalBrain.Runtime.Orleans.Synapses;

internal sealed class PublishFaults
{
    private string? _failNext;

    public bool FailAfterAppend { get; set; }

    public void FailNextAfterAppend(NeuronId publisher) => Volatile.Write(ref _failNext, publisher.ToString());

    public bool DuplicateEach { get; set; }

    public Func<NeuronId, Signal, Task>? BeforeGateCommit { get; set; }

    internal bool ShouldFail(NeuronId publisher)
    {
        if (FailAfterAppend) { return true; }
        var armed = Volatile.Read(ref _failNext);
        return armed is not null && armed == publisher.ToString() && Interlocked.CompareExchange(ref _failNext, null, armed) == armed;
    }
}
