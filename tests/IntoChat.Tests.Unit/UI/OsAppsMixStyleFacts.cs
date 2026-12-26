using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Tests.Unit.UI;

public sealed class KitPurificationFacts
{
    private sealed record SaveSignal(string Id) : DigitalBrain.Signal;

    [Fact]
    public void FieldStoresPresentationMetadataDirectlyEvenWithoutCommand()
    {
        var field = (Kit.Field("Monthly Cap", FieldKind.Number, "Enter USD") with
        {
            Label = "Budget",
            Value = "50",
            Helper = "Max monthly spend",
            Error = "Must be positive",
        }).InlineSave("dirty", "Apply");

        Assert.Equal("Budget", field.Label);
        Assert.Equal("50", field.Value);
        Assert.Equal("Max monthly spend", field.Helper);
        Assert.Equal("Must be positive", field.Error);
        Assert.Equal("dirty", field.InlineSaveState);
        Assert.Equal("Apply", field.InlineSaveLabel);
        Assert.Null(field.OnSubmit);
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
        var button = Kit.Button("Save", new SaveSignal("cap-1"), ButtonVariant.Primary, Icons.Check, key: "save-budget", small: true)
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
        var row = Kit.HStack(Space.Xs, new Text("A"), null, new Spacer(0));

        Assert.Equal(Space.Xs, row.Gap);
        Assert.Equal(2, row.Children.Count);
    }
}
