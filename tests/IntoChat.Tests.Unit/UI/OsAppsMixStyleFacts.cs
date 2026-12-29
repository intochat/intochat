using IntoChat.Rules;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Theme;

namespace IntoChat.Tests.Unit.UI;

public sealed class KitPurificationFacts
{
    private sealed record SaveSignal(string Id) : DigitalBrain.Signal;

    [Fact]
    public void TextBoxStoresPresentationMetadataDirectlyEvenWithoutCommand()
    {
        var box = new TextBox(
            Key: "textbox:budget",
            Label: "Budget",
            Kind: TextBoxKind.Number,
            Value: "50",
            Placeholder: "Enter USD",
            Helper: "Max monthly spend",
            Error: "Must be positive");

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
        var button = new Button("save-budget", "Save", Variant: ButtonVariant.Primary, Icon: Icons.Check)
            .Sends(new SaveSignal("cap-1"))
            .WithSize(ControlSize.Sm)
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
        var row = Layout.HStack(Space.Xs, new Text("A"), null, new Text("B"));

        Assert.Equal(Space.Xs, row.Gap);
        Assert.Equal(2, row.Children.Count);
    }
}
