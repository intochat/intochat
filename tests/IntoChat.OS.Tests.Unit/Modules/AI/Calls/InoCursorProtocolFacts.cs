using System.Text;
using IntoChat.OS.Modules.AI.Calls.Application;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Calls;

public sealed class InoCursorProtocolFacts
{
    [Fact]
    public void EncodeCursorAndProposal_ClampsCoordinatesAndSerializesAotJson()
    {
        var cursorJson = Encoding.UTF8.GetString(InoCursorProtocol.EncodeCursor(1.5, -0.2));
        Assert.Contains("\"type\":\"cursor\"", cursorJson);
        Assert.Contains("\"nx\":1", cursorJson);
        Assert.Contains("\"ny\":0", cursorJson);

        var proposalJson = Encoding.UTF8.GetString(InoCursorProtocol.EncodeActionProposal("act-1", "Click Merge", 0.4, 0.6));
        Assert.Contains("\"type\":\"ino_action_proposal\"", proposalJson);
        Assert.Contains("\"actionId\":\"act-1\"", proposalJson);
        Assert.Contains("\"label\":\"Click Merge\"", proposalJson);
    }

    [Fact]
    public void TryDecodeDecision_ParsesApprovedDecisionAndRejectsInvalidPayloads()
    {
        var valid = Encoding.UTF8.GetBytes("""{"type":"ino_action_decision","actionId":"act-42","approved":true}""");
        var decoded = InoCursorProtocol.TryDecodeDecision(valid);

        Assert.NotNull(decoded);
        Assert.Equal("act-42", decoded!.ActionId);
        Assert.True(decoded.Approved);

        var invalid = Encoding.UTF8.GetBytes("""{"type":"other","actionId":"act-42","approved":true}""");
        Assert.Null(InoCursorProtocol.TryDecodeDecision(invalid));
    }
}
