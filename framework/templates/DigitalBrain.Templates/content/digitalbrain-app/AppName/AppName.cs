using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.Units;

namespace APP_NAMESPACE;

[Signal("APP_ID.open")]
public sealed record Opened : Signal;

public sealed record APP_CLASSState(string Message)
{
    public APP_CLASSState() : this("Welcome to APP_CLASS.") { }
}

[Neuron("app.APP_ID")]
public sealed class APP_CLASS : Screen<APP_CLASSState>
{
    [On]
    public Task Open(Opened signal) => Show(new APP_CLASSState("Welcome to APP_CLASS."));

    protected override View Render(APP_CLASSState state) => new("APP_CLASS", new Column([new Text(state.Message)]));
}
