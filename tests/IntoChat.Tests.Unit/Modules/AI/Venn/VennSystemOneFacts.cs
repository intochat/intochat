using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.SystemOne;

namespace IntoChat.Tests.Unit.Modules.AI.Venn;

public sealed class VennSystemOneFacts
{
    [Fact]
    public void LocalSystemOneEscalatorParsesChoiceScoreAndNoulJson()
    {
        var questions = new Dictionary<string, SystemOneQuestion>(StringComparer.Ordinal)
        {
            ["route"] = new SystemOneQuestion.Choice("Pick app", new() { ["settings"] = null, ["notes"] = null }),
            ["urgency"] = new SystemOneQuestion.Score("Rate urgency", ["0=low", "1=high"]),
            ["needs_tools"] = new SystemOneQuestion.Noul("Needs external tools?"),
        };

        var json = """{"route":{"choice":"settings","confidence":0.92},"urgency":{"score":0.8,"confidence":0.85},"needs_tools":{"noul":0.1}}""";
        var parsed = LocalSystemOneEscalator.ParseAnswers(ModelReply.Parse(json, SystemOneJson.Default.DictionaryStringJsonElement), questions);

        var route = Assert.IsType<SystemOneAnswer.Choice>(parsed["route"]);
        Assert.Equal("settings", route.Value);
        Assert.Equal(0.92, route.Confidence, 2);

        var urgency = Assert.IsType<SystemOneAnswer.Score>(parsed["urgency"]);
        Assert.Equal(0.8, urgency.Value, 2);

        var needsTools = Assert.IsType<SystemOneAnswer.Noul>(parsed["needs_tools"]);
        Assert.Equal(0.1, needsTools.Value, 2);
    }
}
