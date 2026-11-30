using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Apps.Scripts;

[GenerateSerializer, Alias("scripts.cursor-state")]
internal sealed record ScriptCursorState([property: Id(0)] long Position)
{
    public ScriptCursorState() : this(0) { }
}

[Neuron("script.cursor")]
internal sealed class ScriptCursorNeuron : Neuron<ScriptCursorState>, IScriptCursor
{
    public Task<long> Position() => Task.FromResult(State.Position);

    public Task Ack(long position) => position <= State.Position ? Task.CompletedTask : Store(new ScriptCursorState(position));
}
