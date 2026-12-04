// Reusable IntoChat OS C# Behavior Skill: ino/post-call-synthesizer.cs
// Reacts to CallRecordingReady from PlaudNeuron, matches against overlapping Calendar meetings (±30 min),
// upserts (:Recording)-[:RECORDED_DURING]->(:Meeting) into IRelateGraph, stages follow-up tasks + Gmail preview
// (never auto-sending external email), and emits a proactive approval prompt in Ino.

using IntoChat.OS.Modules.Plugins.Connectors;
using IntoChat.OS.Modules.Plugins.Plaud;

public static class PostCallSynthesizerBehavior
{
    private static readonly PostCallSynthesizerService Service = new();

    public static PostCallSynthesisResult OnCallRecordingReady(
        CallRecordingReady recording,
        IReadOnlyList<CalendarEventRecord> recentMeetings)
    {
        return Service.Synthesize(recording, recentMeetings);
    }
}
