/*
# Engineer

Unified 3-pane Software Engineering workbench (`app.engineer`) combining Flow (Kanban + worker lanes),
Architecture (live Markdraw + 5-Pillar spec), Code (semantic diff + build/test console),
and QA & Telemetry in one `AppShell`.
*/
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.SoftwareEngineering;

public enum EngineerMode
{
    Flow,
    Architecture,
    Code,
    Qa,
}

[GenerateSerializer, Alias("swe.engineer-state")]
public sealed record EngineerState(
    [property: Id(0)] EngineerMode Mode = EngineerMode.Flow,
    [property: Id(1)] string SelectedStoryId = "INT-3312",
    [property: Id(2)] string StatusBanner = "Ready — 3 workers idle")
{
    public EngineerState() : this(EngineerMode.Flow, "INT-3312", "Ready — 3 workers idle") { }
}

[Signal("swe.engineer.set-mode")]
public sealed record SetEngineerMode([property: Id(0)] EngineerMode Mode) : Signal;

[Signal("swe.engineer.select-story")]
public sealed record SelectEngineerStory([property: Id(0)] string StoryId) : Signal;

[Signal("swe.engineer.approve-release")]
public sealed record ApproveEngineerRelease([property: Id(0)] string StoryId) : Signal;

/// <summary>
/// Unified 3-pane Software Engineering workbench (<c>app.engineer</c>) combining
/// Flow, Architecture, Code, and QA &amp; Telemetry in one <see cref="AppShell"/>.
/// </summary>
[Neuron("app.engineer")]
[Screen("app.engineer", Title = "Engineer", Icon = "code-2", Category = "Engineering", Launch = AppLaunch.Maximized)]
public sealed class EngineerScreen : AggregateScreen<EngineerState>
{
    [On]
    public Task OnSetMode(SetEngineerMode command)
        => Show(State with { Mode = command.Mode, StatusBanner = $"Switched to {command.Mode} mode." });

    [On]
    public Task OnSelectStory(SelectEngineerStory command)
        => Show(State with { SelectedStoryId = command.StoryId, StatusBanner = $"Focused {command.StoryId}." });

    [On]
    public Task OnApproveRelease(ApproveEngineerRelease command)
        => Show(State with { StatusBanner = $"Approved & queued release for {command.StoryId}." });

    protected override Node Render(EngineerState state)
    {
        var toolbar = HStack(
            ModeButton("Flow", EngineerMode.Flow, state.Mode),
            ModeButton("Architecture", EngineerMode.Architecture, state.Mode),
            ModeButton("Code", EngineerMode.Code, state.Mode),
            ModeButton("QA & Telemetry", EngineerMode.Qa, state.Mode));

        var leftRail = VStack(
            Text("STORIES & SCOPE"),
            StoryRow("INT-3312", "Unified EngineerScreen + Markdraw", state.SelectedStoryId),
            StoryRow("INT-3313", "Unified Roster + SplitStageCanvas", state.SelectedStoryId),
            StoryRow("INT-3314", "Voice Huddle + Calm Homescreen", state.SelectedStoryId));

        var mainStage = state.Mode switch
        {
            EngineerMode.Flow => VStack(
                Text("Flow — Kanban & Worker Lanes (w1 / w2 / w3)"),
                Text($"Active Story: {state.SelectedStoryId} · {state.StatusBanner}")),
            EngineerMode.Architecture => VStack(
                Text("Architecture — Live Markdraw & 5-Pillar Spec"),
                Text($"Diagram & architectural invariants for {state.SelectedStoryId}.")),
            EngineerMode.Code => VStack(
                Text("Code — Semantic Diff & Build/Test Console"),
                Text($"Targeted verification & diff inspection for {state.SelectedStoryId}.")),
            _ => VStack(
                Text("QA & Telemetry — Live Metrics & Reqnroll Results"),
                Text($"Verification pass rate and live telemetry for {state.SelectedStoryId}.")),
        };

        var inspector = VStack(
            Text("SPECIALIST INSPECTOR"),
            Text(state.StatusBanner),
            PrimaryButton("Approve & Release").Sends(new ApproveEngineerRelease(state.SelectedStoryId)));

        return AppShell(
            "engineer-shell",
            sidebar: leftRail,
            body: mainStage,
            toolbar: toolbar,
            inspector: inspector,
            automationName: "Engineer");
    }

    private static Node ModeButton(string label, EngineerMode target, EngineerMode current)
        => (target == current ? PrimaryButton($"● {label}") : Button(label)).Small().Sends(new SetEngineerMode(target));

    private static Node StoryRow(string id, string title, string selected)
        => Button(id == selected ? $"▸ {id} — {title}" : $"{id} — {title}").Small().Sends(new SelectEngineerStory(id));
}
