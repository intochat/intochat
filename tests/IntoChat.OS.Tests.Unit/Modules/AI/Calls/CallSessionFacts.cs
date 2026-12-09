using DigitalBrain;
using IntoChat.OS.Modules.AI.Calls.Domain;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Calls;

/// <summary>
/// Facts for the one decision site of a call: a friend joining flips the audience, a missing
/// answering model never stops captions, and only the host owner reaches private tools.
/// </summary>
public sealed class CallSessionFacts
{
    private static readonly BrainId Host = new("owner");
    private static CallSession Answering(params string[] humans)
    {
        var session = new CallSession(Host) { Assistant = AssistantPresence.Answering };
        foreach (var human in humans) { session.Joined(human); }
        return session;
    }

    [Fact]
    public void SoloOwnerAnswersFromTheAudioItAlreadyHears()
    {
        var session = Answering("owner");

        Assert.Equal(CallAudience.SoloOwner, session.Audience);
        Assert.Equal(TurnAction.AnswerFromAudio, CallTurnPolicy.Decide(session, addressed: false, asked: false));
    }

    [Fact]
    public void AGroupAnswersOnlyWhenAddressedOrAsked()
    {
        var session = Answering("owner", "friend");

        Assert.Equal(CallAudience.Group, session.Audience);
        Assert.Equal(TurnAction.Capture, CallTurnPolicy.Decide(session, addressed: false, asked: false));
        Assert.Equal(TurnAction.AnswerFromText, CallTurnPolicy.Decide(session, addressed: true, asked: false));
        Assert.Equal(TurnAction.AnswerFromText, CallTurnPolicy.Decide(session, addressed: false, asked: true));
    }

    [Fact]
    public void AFriendJoiningMidCallClosesTheSoloRouteAndALeavingFriendReopensIt()
    {
        var session = Answering("owner");
        Assert.Equal(TurnAction.AnswerFromAudio, CallTurnPolicy.Decide(session, addressed: false, asked: false));

        session.Joined("friend");
        Assert.Equal(CallAudience.Group, session.Audience);
        Assert.Equal(TurnAction.AnswerFromText, CallTurnPolicy.Decide(session, addressed: true, asked: false));

        session.Left("friend");
        Assert.Equal(CallAudience.SoloOwner, session.Audience);
        Assert.Equal(TurnAction.AnswerFromAudio, CallTurnPolicy.Decide(session, addressed: false, asked: false));
    }

    [Fact]
    public void WithoutAnAnsweringModelEveryTurnIsCapturedAndNothingIsAnswered()
    {
        var session = new CallSession(Host);
        session.Joined("owner");

        Assert.Equal(AssistantPresence.CaptionsOnly, session.Assistant);
        Assert.False(session.Answers);
        Assert.Equal(TurnAction.Capture, CallTurnPolicy.Decide(session, addressed: true, asked: true));
    }

    [Fact]
    public void TheOwnerLeavingStopsAnswersButKeepsTheCallCaptioned()
    {
        var session = Answering("friend");
        Assert.False(session.OwnerPresent);
        Assert.Equal(TurnAction.Capture, CallTurnPolicy.Decide(session, addressed: true, asked: true));
    }

    [Fact]
    public void PrivateOwnerToolsFollowTheSpeakerInA1To1AndInAGroup()
    {
        var session = Answering("owner", "friend");

        Assert.True(CallTurnPolicy.MayUseOwnerTools(session, "owner"));
        Assert.False(CallTurnPolicy.MayUseOwnerTools(session, "friend"));
        Assert.False(CallTurnPolicy.MayUseOwnerTools(session, null));
    }

    [Theory]
    [InlineData("Hey Ino, summarize the PR", true)]
    [InlineData("can you check @ino?", true)]
    [InlineData("ino, what time is it", true)]
    [InlineData("hey bob, did you see the PR?", false)]
    [InlineData(null, false)]
    public void AddressingUsesTheAssistantHandle(string? text, bool addressed)
        => Assert.Equal(addressed, CallTurnPolicy.Addressed("ino", text));
}
