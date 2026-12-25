using System.Diagnostics;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Agents;

internal static class AgentTelemetry
{
    internal const string SourceName = "IntoChat.Modules.AI.Agents";
    internal static readonly ActivitySource Source = new(SourceName);
    private const int MaxRecorded = 4_000;

    internal static Activity? Turn(string agent, string conversation, string runId)
    {
        var activity = Source.StartActivity($"invoke_agent {agent}", ActivityKind.Internal);
        activity?.SetTag("gen_ai.operation.name", "invoke_agent");
        activity?.SetTag("gen_ai.agent.name", agent);
        activity?.SetTag("gen_ai.conversation.id", conversation);
        activity?.SetTag("intochat.run.id", runId);
        return activity;
    }

    internal static void Result(Activity? activity, string serialized, bool sensitive)
    {
        if (activity is null)
        {
            return;
        }

        var failed = serialized.Contains("\"isError\":true", StringComparison.Ordinal);
        activity.SetStatus(failed ? ActivityStatusCode.Error : ActivityStatusCode.Ok);
        if (sensitive)
        {
            activity.SetTag("gen_ai.tool.call.result", Clip(serialized));
        }
    }

    internal static void Failed(Activity? activity, Exception error)
    {
        activity?.SetStatus(ActivityStatusCode.Error, error.Message);
        activity?.AddException(error);
    }

    internal static void FirstToken(Activity? turn, TimeSpan elapsed)
    {
        if (turn is null)
        {
            return;
        }

        turn.AddEvent(new ActivityEvent("gen_ai.first_token", tags: new ActivityTagsCollection
        {
            ["intochat.first_token_ms"] = elapsed.TotalMilliseconds,
        }));
    }

    private static string? Text(FunctionCallContent call, string name)
        => call.Arguments?.TryGetValue(name, out var value) == true ? value?.ToString() : null;

    private static string Clip(string text) => text.Length <= MaxRecorded ? text : text[..MaxRecorded] + "…";
}
