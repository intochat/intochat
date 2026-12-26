using IntoChat.Rules;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Nodes;

namespace IntoChat.Tests.Unit.UI;

public sealed class KitPurificationFacts
{
    private sealed record SaveSignal(string Id) : DigitalBrain.Signal;

    [Fact]
    public void TextBoxStoresPresentationMetadataDirectlyEvenWithoutCommand()
    {
        var box = Ui.TextBox(
            key: "textbox:budget",
            label: "Budget",
            kind: TextBoxKind.Number,
            value: "50",
            placeholder: "Enter USD",
            helper: "Max monthly spend",
            error: "Must be positive");

        Assert.Equal("Budget", box.Label);
        Assert.Equal("50", box.Value);
        Assert.Equal("Max monthly spend", box.Helper);
        Assert.Equal("Must be positive", box.Error);
        Assert.Null(box.OnSubmit);
    }

    private sealed record FailingRule(string Name, string BrokenMessage) : Rule(Name)
    {
        public override bool Broken => true;
        public override string Message => BrokenMessage;
    }

    [Fact]
    public void ButtonStoresGuardReasonWithoutMutatingSignalCommandArgs()
    {
        var brokenRule = new FailingRule("budget", "Budget exceeds limit");
        var button = Ui.Button("save-budget", "Save", new SaveSignal("cap-1"), ButtonVariant.Primary, Icons.Check, small: true)
            .Guard(brokenRule);

        Assert.False(button.Enabled);
        Assert.Equal("Budget exceeds limit", button.GuardReason);
        Assert.Equal(ButtonVariant.Primary, button.Variant);
        Assert.Equal(ControlSize.Sm, button.Size);
        Assert.NotNull(button.Command);
        Assert.NotNull(button.Command!.Args);
        Assert.False(button.Command.Args!.Value.TryGetProperty("guardReason", out _));
    }

    [Fact]
    public void LayoutHelpersCompactNullChildren()
    {
        var row = Ui.HStack(Space.Xs, Ui.Text("A"), null, Ui.Text("B"));

        Assert.Equal(Space.Xs, row.Gap);
        Assert.Equal(2, row.Children.Count);
    }
}
