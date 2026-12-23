using IntoChat.Rules;
using IntoChat.UI;

namespace IntoChat.Tests.Unit.UI;

public sealed class KitPurificationFacts
{
    private sealed record SaveSignal(string Id) : DigitalBrain.Signal;

    [Fact]
    public void FieldBuilderStoresPresentationMetadataDirectlyOnFieldEvenWithoutCommand()
    {
        var field = (Field)Kit.Field("Monthly Cap", FieldKind.Number, "Enter USD")
            .Label("Budget")
            .Value("50")
            .Description("Max monthly spend")
            .Error("Must be positive")
            .InlineSave("dirty", "Apply")
            .ToNode();

        Assert.Equal("Budget", field.Label);
        Assert.Equal("50", field.Value);
        Assert.Equal("Max monthly spend", field.Helper);
        Assert.Equal("Must be positive", field.Error);
        Assert.Equal("dirty", field.InlineSaveState);
        Assert.Equal("Apply", field.InlineSaveLabel);
        Assert.Null(field.OnSubmit);
    }

    [Fact]
    public void ButtonBuilderStoresGuardReasonOnButtonWithoutMutatingSignalCommandArgs()
    {
        var brokenRule = Rule.Fail("Budget exceeds limit");
        var button = Kit.PrimaryButton("Save", Icons.Check)
            .Key("save-budget")
            .Small()
            .Guard(brokenRule)
            .Sends(new SaveSignal("cap-1"))
            .ToButton();

        Assert.False(button.Enabled);
        Assert.Equal("Budget exceeds limit", button.GuardReason);
        Assert.Equal(ButtonVariant.Primary, button.Variant);
        Assert.Equal(ControlSize.Sm, button.Size);
        Assert.NotNull(button.Command);
        Assert.NotNull(button.Command!.Args);
        Assert.False(button.Command.Args!.Value.TryGetProperty("guardReason", out _));
    }

    [Fact]
    public void FilterPillUsesSemanticButtonVariants()
    {
        var active = Kit.FilterPill("Active", selected: true).ToButton();
        var inactive = Kit.FilterPill("All", selected: false).ToButton();

        Assert.Equal(ButtonVariant.Primary, active.Variant);
        Assert.Equal(ButtonVariant.Ghost, inactive.Variant);
        Assert.True(active.Small);
        Assert.True(inactive.Small);
    }
}
