using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.Units;
using IntoChat.CiRunners;
using IntoChat.Features.Studios.Shared;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Linear.Signals;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.SoftwareEngineering;

[Neuron("app.engineer")]
[OwnerSurface]
[Screen("app.engineer", Title = "Engineer", Icon = "code-2", Category = "Engineering", Launch = AppLaunch.Maximized)]
public sealed partial class EngineerScreen : AggregateScreen<EngineerState>
{
    public const string AppName = "engineer";
    public const string ApproveReleaseButtonKey = "engineer-approve-release";
    public const string ModeTabsKey = "engineer-mode-tabs";

    private readonly ILogger _logger;
    private readonly IConfiguration? _configuration;

    static EngineerScreen() => RuntimeProtocol.Register(EngineerJsonContext.Default);

    [ActivatorUtilitiesConstructor]
    public EngineerScreen(ILogger<EngineerScreen> logger, IConfiguration? configuration = null)
    {
        _logger = logger;
        _configuration = configuration;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<EngineerScreen>(
        AppName,
        "1.0.0",
        description: "Unified 3-pane Software Engineering workbench projecting Linear, IWork, and WorkspaceFiles across Flow, Architecture, Code, and QA & Release.",
        operations:
        [
            new("open", "Open Engineer and refresh projected Linear stories, durable work runs, and workspace specs."),
            new("open-repo", "Bind or open a local git repository in the Engineer workbench."),
            new("set-mode", "Switch the active workbench lens across Flow, Architecture, Code, and QA."),
            new("select-story", "Select a story in the scope rail and load its workspace spec artifact."),
            new("approve-release", "Owner-only sign-off to publish ReleaseApproved for a verified release branch."),
            new("ask-engineer", "Send a 1:1 prompt to an engineering role skill."),
        ],
        toolbar: [new("open", Icon: "refresh-cw", Label: "Refresh"), new("approve-release", Icon: "shield-check", Label: "Approve & Release")]);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChild<ITabStripControl, SelectionChanged>(ModeTabsKey);
        await FollowOptionalAsync<IWork, WorkChanged>(IWork.DefaultKey, _logger);
        await FollowOptionalAsync<ILinearTeam, LinearIssueCreated>(SweExperienceDefaults.DefaultLinearTeam, _logger);
        await FollowOptionalAsync<ILinearTeam, LinearIssueTransitioned>(SweExperienceDefaults.DefaultLinearTeam, _logger);
        await FollowOptionalAsync<ICiRunnerPool, CiRunnerPoolStateChanged>(ICiRunnerPool.DefaultKey, _logger);
        await FollowOptionalAsync<ICiRunnerPool, CiJobStarted>(ICiRunnerPool.DefaultKey, _logger);
        await FollowOptionalAsync<ICiRunnerPool, CiJobCompleted>(ICiRunnerPool.DefaultKey, _logger);
        await RefreshFromTwinsAsync(State, cancellationToken);
    }

    [On]
    public Task OnModeTabChanged(SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        if (SignalChild != ModeTabsKey || !Enum.TryParse<EngineerMode>(changed.Id, ignoreCase: true, out var parsed)) { return Task.CompletedTask; }
        return Show(State with { Mode = parsed, StatusBanner = $"Switched to {parsed} mode." });
    }

    [On]
    public Task Open(EngineerOpen command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var next = State with
        {
            Mode = command.Mode ?? State.Mode,
            SelectedStoryId = string.IsNullOrWhiteSpace(command.StoryId) ? State.SelectedStoryId : command.StoryId.Trim(),
            MilestoneSlug = string.IsNullOrWhiteSpace(command.MilestoneSlug) ? State.MilestoneSlug : command.MilestoneSlug.Trim(),
            DevBoxId = string.IsNullOrWhiteSpace(command.DevBoxId) ? State.DevBoxId : command.DevBoxId.Trim(),
        };
        return RefreshFromTwinsAsync(next, ct);
    }

    [On]
    public async Task OnOpenRepo(EngineerOpenRepo command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var requested = !string.IsNullOrWhiteSpace(command.Repository)
            ? command.Repository.Trim()
            : (!string.IsNullOrWhiteSpace(command.Value) ? command.Value.Trim() : WorkspacePathResolver.ResolveDefaultWorkspacePath(_configuration));

        if (TryResolveTwin<ICodebaseSession>(ICodebaseSession.DefaultKey) is { } session)
        {
            try
            {
                var info = await session.Open(requested, cancellationToken: ct);
                var bound = string.IsNullOrWhiteSpace(info.Repository) ? requested : info.Repository;
                await RefreshFromTwinsAsync(State with { Repository = bound, StatusBanner = $"Opened repository {bound}." }, ct);
            }
            catch (InvalidOperationException error)
            {
                await Show(State with { StatusBanner = error.Message });
            }
            return;
        }

        var resolved = Directory.Exists(requested) ? Path.GetFullPath(requested) : requested;
        await Show(State with { Repository = resolved, StatusBanner = $"Bound workspace {resolved}." });
    }

    [On]
    public Task OnSetMode(SetEngineerMode command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Show(State with { Mode = command.Mode, StatusBanner = $"Switched to {command.Mode} mode." });
    }

    [On]
    public Task OnSelectStory(SelectEngineerStory command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var storyId = string.IsNullOrWhiteSpace(command.StoryId) ? State.SelectedStoryId : command.StoryId.Trim();
        return RefreshFromTwinsAsync(State with { SelectedStoryId = storyId, StatusBanner = $"Focused {storyId}." }, ct);
    }

    [On]
    public async Task OnAskEngineer(AskEngineer command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command.Prompt)) { return; }
        var role = string.IsNullOrWhiteSpace(command.Role) ? EngineerView.RoleForMode(State.Mode) : command.Role.Trim();
        await Publish(new SweRolePromptRequested(role, command.Prompt.Trim(), State.MilestoneSlug, State.SelectedStoryId));
        await Show(State with { StatusBanner = $"Sent prompt to @{role} for {State.SelectedStoryId}." });
    }

    [On]
    [PersonOnly("Merging a release branch to main requires owner sign-off.")]
    public async Task OnApproveRelease(ApproveEngineerRelease command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        _ = ct;
        RequirePersonCaller();

        var (milestoneSlug, releaseBranch, devBoxId, releaseSha, targetBranch) = NormalizeReleaseArgs(command);
        var blocked = Decision.Check(
            "approve-release",
            Decision.Rule("release_branch_required", releaseBranch, static b => string.IsNullOrWhiteSpace(b), "No release branch is ready for approval."),
            Decision.Rule("otel_errors_present", State.OTelErrorSpans, static errs => errs > 0, "Cannot approve release while OTel error spans are non-zero."));
        if (blocked is not null) { await ApplyDecisionAsync(blocked); return; }
        await Publish(new ReleaseApproved(milestoneSlug, releaseBranch, devBoxId, releaseSha, targetBranch));
        await Show(State with { MilestoneSlug = milestoneSlug, ReleaseBranch = releaseBranch, DevBoxId = devBoxId, ReleaseCommitSha = releaseSha, IsApproved = true, StatusBanner = $"Approved & queued release {releaseBranch} -> {targetBranch}." });
    }

    private (string Milestone, string ReleaseBranch, string DevBoxId, string? ReleaseSha, string TargetBranch) NormalizeReleaseArgs(ApproveEngineerRelease command)
    {
        var milestone = !string.IsNullOrWhiteSpace(command.MilestoneSlug)
            ? command.MilestoneSlug.Trim()
            : (!string.IsNullOrWhiteSpace(State.MilestoneSlug) ? State.MilestoneSlug : (command.StoryId ?? State.SelectedStoryId));
        var releaseBranch = !string.IsNullOrWhiteSpace(command.ReleaseBranch)
            ? command.ReleaseBranch.Trim()
            : (!string.IsNullOrWhiteSpace(State.ReleaseBranch) ? State.ReleaseBranch : (string.IsNullOrWhiteSpace(milestone) ? string.Empty : $"release/{milestone}"));
        var devBoxId = string.IsNullOrWhiteSpace(command.DevBoxId) ? State.DevBoxId : command.DevBoxId.Trim();
        var releaseSha = string.IsNullOrWhiteSpace(command.ReleaseCommitSha) ? State.ReleaseCommitSha : command.ReleaseCommitSha.Trim();
        var targetBranch = string.IsNullOrWhiteSpace(command.TargetBranch) ? "main" : command.TargetBranch.Trim();
        return (milestone, releaseBranch, devBoxId, releaseSha, targetBranch);
    }

    protected override Node Render(EngineerState state)
        => EngineerView.Render(
            state,
            WorkspacePathResolver.ResolveDefaultWorkspacePath(_configuration),
            LastRejection,
            Child<ITabStripControl, TabStripProps>,
            Child<IKanbanControl, KanbanProps>,
            Child<IMarkdrawCanvas, CanvasProps>,
            Child<IDiffControl, CodeDiffProps>,
            Child<IQueryTableControl, QueryTableProps>);
}
