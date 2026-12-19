using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;

namespace IntoChat.OS.Modules.UI.Controls;

[Neuron("control.button"), Publishes(typeof(Clicked))]
public sealed class ButtonNeuron : ControlNeuron<ButtonState, ButtonProps>, IButtonControl
{
    [On]
    public Task Click(Click command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Show(State with { ClickCount = State.ClickCount + 1 }, new Clicked(Key));
    }

    protected override View Render(ButtonState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new ButtonView(Key, state.ClickCount));
    }
}

[Neuron("control.checkBox"), Publishes(typeof(Toggled))]
public sealed class CheckBoxNeuron : ControlNeuron<CheckBoxState, CheckBoxProps>, ICheckBoxControl
{
    [On]
    public Task SetChecked(SetChecked command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return SetOn(Props?.IsOn, State.IsOn, command.IsOn, on => State with { IsOn = on });
    }

    protected override View Render(CheckBoxState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new CheckBoxView(Key, state.IsOn));
    }
}

[Neuron("control.toggleSwitch"), Publishes(typeof(Toggled))]
public sealed class ToggleSwitchNeuron : ControlNeuron<ToggleSwitchState, ToggleSwitchProps>, IToggleSwitchControl
{
    [On]
    public Task SetChecked(SetChecked command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return SetOn(Props?.IsOn, State.IsOn, command.IsOn, on => State with { IsOn = on });
    }

    protected override View Render(ToggleSwitchState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new ToggleSwitchView(Key, state.IsOn));
    }
}

[Neuron("control.slider"), Publishes(typeof(ValueChanged))]
public sealed class SliderNeuron : ControlNeuron<SliderControlState, SliderProps>, ISliderControl
{
    [On]
    public Task SetValue(SetValue command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!double.IsFinite(command.Value)) { throw new ArgumentOutOfRangeException(nameof(command), "A slider's value is a finite number."); }
        if (Props?.Value is not null) { return Publish(new ValueChanged(command.Value)); }
        return command.Value == State.Value ? Task.CompletedTask : Show(State with { Value = command.Value }, new ValueChanged(command.Value));
    }

    protected override View Render(SliderControlState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new SliderView(Key, state.Value));
    }
}

[Neuron("control.stepper"), Publishes(typeof(SelectionChanged))]
public sealed class StepperNeuron : ControlNeuron<StepperControlState, StepperProps>, IStepperControl
{
    [On]
    public Task Select(Select command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
        if (Props?.ActiveStepId is not null) { return Publish(new SelectionChanged(command.Id)); }
        return command.Id == State.ActiveStepId ? Task.CompletedTask : Show(State with { ActiveStepId = command.Id }, new SelectionChanged(command.Id));
    }

    protected override View Render(StepperControlState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new StepperView(Key, state.ActiveStepId));
    }
}

[Neuron("control.expander"), Publishes(typeof(Expanded))]
public sealed class ExpanderNeuron : ControlNeuron<ExpanderState, ExpanderProps>, IExpanderControl
{
    [On]
    public Task Expand(Expand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.IsExpanded == State.IsExpanded
            ? Task.CompletedTask
            : Show(State with { IsExpanded = command.IsExpanded }, new Expanded(command.IsExpanded));
    }

    protected override View Render(ExpanderState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new ExpanderView(Key, state.IsExpanded));
    }
}
