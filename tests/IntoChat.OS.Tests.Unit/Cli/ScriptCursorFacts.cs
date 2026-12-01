using DigitalBrain;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Tests.Unit.Cli;

// The subscriber keys are persisted (the journal keeps each follow's cursor under its subscriber): the brain-wide key is the one
// scripts have always had, and a follow of one publisher gets its own.
public sealed class ScriptCursorFacts
{
    [Fact]
    public void A_brain_wide_follow_keeps_the_scripts_key_and_a_publisher_follow_gets_its_own()
    {
        var button = NeuronId.Parse("owner/control.button/send");

        Assert.Equal("owner/script/poems", IScriptCursor.Subscriber("owner", "poems", null).ToString());
        Assert.Equal("owner/script/poems@owner/control.button/send", IScriptCursor.Subscriber("owner", "poems", button).ToString());
        Assert.Equal("poems", IScriptCursor.ScriptOf(IScriptCursor.Subscriber("owner", "poems", button)));
    }

    [Fact]
    public void A_publisher_parses_once_blank_is_brain_wide_and_a_malformed_one_is_refused()
    {
        Assert.Null(IScriptCursor.Publisher(null));
        Assert.Null(IScriptCursor.Publisher(" "));
        Assert.Equal(NeuronId.Parse("owner/control.button/send"), IScriptCursor.Publisher("owner/control.button/send"));
        Assert.Throws<ArgumentException>(() => IScriptCursor.Publisher("not-a-neuron"));
    }
}
