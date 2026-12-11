using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using DigitalBrain.Units;
using IntoChat.OS.Modules.UI.Controls;

namespace IntoChat.OS.Apps.Tests.Unit.Controls;

public sealed record RedirectParentState
{
    public bool Consent { get; init; }

    public bool Free { get; init; }

    public string? Submitted { get; init; }
}

[Signal("test.set-consent")]
public sealed record TestSetConsent(string Key, bool IsOn) : Signal;

[Signal("test.submit-form")]
public sealed record TestSubmitForm(IReadOnlyDictionary<string, string>? Values = null) : Signal;

/*
# Redirect parent

A test parent whose consent switch and form carry its own commands (ToggleSwitchProps.OnChange, FormProps.OnSubmit), beside a plain
switch it follows. It records the agency each change reached it with.
*/
[Neuron("test.redirect-parent")]
public sealed class RedirectParent : Screen<RedirectParentState>
{
    public static List<(string Change, Agency Agency)> Seen { get; } = [];

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChild<ToggleSwitchNeuron, Toggled>("free");
    }

    protected override View Render(RedirectParentState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new("Parent", new Column([
            Child<ToggleSwitchNeuron, ToggleSwitchProps>("consent", new ToggleSwitchProps("", IsOn: state.Consent,
                OnChange: ScreenCommands.Sends(new TestSetConsent("consent", state.Consent)))),
            Child<ToggleSwitchNeuron, ToggleSwitchProps>("free", new ToggleSwitchProps("Free", IsOn: state.Free)),
            Child<FormNeuron, FormProps>("form", new FormProps([new FormInput("code", "Code")], "Go",
                OnSubmit: ScreenCommands.Sends(new TestSubmitForm()))),
        ]));
    }

    [On]
    public Task OnSetConsent(TestSetConsent change)
    {
        ArgumentNullException.ThrowIfNull(change);
        Seen.Add(($"consent:{change.Key}:{change.IsOn}", Context.Caller!.Agency));
        return Show(State with { Consent = change.IsOn });
    }

    [On]
    public Task OnSubmitForm(TestSubmitForm submit)
    {
        ArgumentNullException.ThrowIfNull(submit);
        Seen.Add(($"form:{submit.Values?["code"]}", Context.Caller!.Agency));
        return Show(State with { Submitted = submit.Values?["code"] });
    }

    [On]
    public Task OnToggled(Toggled toggled)
    {
        ArgumentNullException.ThrowIfNull(toggled);
        if (SignalChild != "free") { return Task.CompletedTask; }
        Seen.Add(($"free:{toggled.IsOn}", Context.Caller!.Agency));
        return Show(State with { Free = toggled.IsOn });
    }
}

// #698 Design: a control whose change is its parent's own act carries the parent's command (ToggleSwitchProps.OnChange,
// FormProps.OnSubmit), the way a button does. The parent's Send answers it in the same call, as the person's own press, and the child is
// not reached. A change the parent only follows (Toggled) still reaches it as a reaction, which is never the person in person.
[Collection(nameof(CommandRedirectFacts))]
public sealed class CommandRedirectFacts : IAsyncDisposable
{
    private static readonly BrainId Brain = new("local");
    private static readonly NeuronId ParentId = new(Brain, "test.redirect-parent", "main");

    private readonly IDisposable _owner;
    private readonly TestOS _os = TestOS.Local();

    public CommandRedirectFacts()
    {
        RedirectParent.Seen.Clear();
        _os.Register<RedirectParent>();
        _os.Register<ToggleSwitchNeuron>();
        _os.Register<FormNeuron>();
        _owner = _os.Edge.Enter(TestCallers.Stand(_os.Edge.Person("local", "local", Brain), Standing.Owner));
    }

    private IScreen Parent => _os.Get<IScreen>(ParentId);

    private static Command Command(string target, string signal, object args)
        => new(target, signal, JsonSerializer.SerializeToElement(args, JsonSerializerOptions.Web));

    private Signal[] Signals(string type, string key)
        => [.. _os.Journal(Brain).Signals(new NeuronId(Brain, type, ScreenExtensions.ChildAddress(ParentId, key))).Select(entry => entry.Signal)
            .Where(signal => signal is not StateChanged && signal is not ViewChanged)];

    [Fact]
    public async Task A_switch_that_carries_its_parents_command_is_answered_by_the_parent_in_the_same_call()
    {
        await Parent.Read();

        await Parent.Dispatch(Command("consent", "control.setChecked", new { isOn = true }));
        await _os.Idle();

        var (change, agency) = Assert.Single(RedirectParent.Seen);
        Assert.Equal("consent:consent:True", change);
        // The owner's own call: not delegated to a reaction.
        Assert.IsType<Agency.Direct>(agency);
        // The switch itself was not reached: it signalled nothing.
        Assert.Empty(Signals("control.toggleSwitch", "consent"));
    }

    [Fact]
    public async Task A_form_that_carries_its_parents_command_submits_on_the_parent_with_its_values()
    {
        await Parent.Read();

        await Parent.Dispatch(Command("form", "control.submit", new { values = new Dictionary<string, string> { ["code"] = "ABCD" } }));
        await _os.Idle();

        var (change, agency) = Assert.Single(RedirectParent.Seen);
        Assert.Equal("form:ABCD", change);
        Assert.IsType<Agency.Direct>(agency);
        Assert.Empty(Signals("control.form", "form"));
    }

    [Fact]
    public async Task A_toggled_the_parent_only_follows_still_reaches_it_as_a_reaction_never_in_person()
    {
        await Parent.Read();

        await Parent.Dispatch(Command("free", "control.setChecked", new { isOn = true }));
        await _os.Idle();

        var (change, agency) = Assert.Single(RedirectParent.Seen);
        Assert.Equal("free:True", change);
        // Delegated (to the parent's hop and the reaction), so never the person in person: a consent gate refuses it.
        Assert.IsType<Agency.Delegated>(agency);
    }

    [Fact]
    public void Button_tabs_combo_list_checkbox_and_searchBox_props_redirect_commands_to_parent()
    {
        static Command Target(string signal, object? args = null)
            => new(".", signal, args is null ? null : JsonSerializer.SerializeToElement(args, JsonSerializerOptions.Web));

        var btnRedirect = new ButtonProps("Run", OnClick: Target("app.run")).RedirectOf("control.click", null);
        Assert.NotNull(btnRedirect);
        Assert.Equal("app.run", btnRedirect.Signal);

        var tabRedirect = new TabStripProps([new("a", "A")], SelectedId: "a", OnSelect: Target("app.tab"))
            .RedirectOf("control.select", JsonSerializer.SerializeToElement(new { id = "b" }, JsonSerializerOptions.Web));
        Assert.NotNull(tabRedirect);
        Assert.Equal("b", tabRedirect.Args?.GetProperty("id").GetString());

        var comboRedirect = new ComboBoxProps("Studio", [new("photocraft", "PhotoCraft")], SelectedId: "photocraft", OnSelect: Target("app.studio"))
            .RedirectOf("control.select", JsonSerializer.SerializeToElement(new { id = "filmcraft" }, JsonSerializerOptions.Web));
        Assert.NotNull(comboRedirect);
        Assert.Equal("filmcraft", comboRedirect.Args?.GetProperty("id").GetString());

        var listRedirect = new ListBoxProps([new("x", "X")], SelectedId: "x", OnSelect: Target("app.item"))
            .RedirectOf("control.select", JsonSerializer.SerializeToElement(new { id = "y" }, JsonSerializerOptions.Web));
        Assert.NotNull(listRedirect);
        Assert.Equal("y", listRedirect.Args?.GetProperty("id").GetString());

        var checkRedirect = new CheckBoxProps("Agree", IsOn: false, OnChange: Target("app.check"))
            .RedirectOf("control.setChecked", JsonSerializer.SerializeToElement(new { isOn = true }, JsonSerializerOptions.Web));
        Assert.NotNull(checkRedirect);
        Assert.True(checkRedirect.Args?.GetProperty("isOn").GetBoolean());

        var searchRedirect = new SearchBoxProps("Filter", Value: "", OnSearch: Target("app.search"))
            .RedirectOf("control.search", JsonSerializer.SerializeToElement(new { value = "ino" }, JsonSerializerOptions.Web));
        Assert.NotNull(searchRedirect);
        Assert.Equal("ino", searchRedirect.Args?.GetProperty("value").GetString());
    }

    public async ValueTask DisposeAsync()
    {
        _owner.Dispose();
        await _os.DisposeAsync();
    }
}
