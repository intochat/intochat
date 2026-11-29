using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Flutter.Conversations;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Apps.Ino.Contracts;

[NeuronAlias("ino.messenger")]
[DefaultNeuronType("ino.messenger")]
[Internal]
public interface IInoMessengerStore
{
    Task<ConversationView?> ReadConversationAsync(string conversationId);
    Task SayAsync(string conversationId, string prompt, ModelId? model = null);
    Task StopAsync(string conversationId);
    Task RegenerateAsync(string conversationId, EntryId reply);
    Task PostAsync(string conversationId, string text, string postId);
    Task SeatInoAsync(string conversationId, UserSettingsState settings, string? effectiveModel);
    Task ConfigureSharedRoomAsync(string conversationKey, ThreadTrustPosture posture, ThreadKind kind, string title);
    Task PasteLinkAsync(string conversationId, Guid requestId, string app, string input, string text);
    Task<string?> ReadLinksJsonAsync();
    Task<ThreadShelf?> ReadShelfAsync();
    Task<ThreadPage?> ReadSessionsAsync(int take = 20);
    Task<ThreadPage?> ReadArchivedSessionsAsync(int take = 50);
    Task<string[]?> ReadRecentConversationsAsync();
    Task OpenSessionAsync(string conversationId, string? specialistTitle = null);
    Task MarkReadAsync(string conversationId, long revision);
    Task RenameSessionAsync(string conversationId, string title);
    Task SetSessionModelAsync(string conversationId, string modelId);
    Task SetFavouriteAsync(string conversationId, bool favourite);
    Task SetPinnedAsync(string conversationId, bool pinned);
    Task SetFolderAsync(string conversationId, string? folder);
    Task ArchiveAsync(string conversationId);
    Task UnarchiveAsync(string conversationId);
    Task ClearTodayAsync();
    Task<NeuronId?> CreateSharedRoomAsync(string title, ThreadKind kind);
    Task RegisterSquadSessionAsync(string conversationId, string title);
    Task<Approval[]?> ReadApprovalsAsync();
    Task<string[]?> ReadGrantSummariesAsync();
}

[NeuronAlias("ino.model-runtime")]
[DefaultNeuronType("ino.model-runtime")]
[Internal]
public interface IInoModelRuntime
{
    Task<UserSettingsState?> ReadSettingsAsync();
    Task<UserSettingsState> ReadRequiredSettingsAsync();
    Task<bool> SetSmartAsync(bool on);
    Task<InoRuntimeView> ReadRuntimeViewAsync(UserSettingsState? settings = null);
    Task<InoResolvedModel> ResolveModelForSettingsAsync(UserSettingsState settings);
    Task<bool> IsMissingLocalOllamaAsync();
    Task EnsureProfileContextAsync();
    Task<bool> IsBudgetExceededAsync();
    Task RecordComputeTokensAsync(long tokens);
    Task<string> ApplyLocalModelAsync(string? requestedModel);
    Task<InoChooseModelResult> ChooseModelAsync(string model, bool makeDefault, string? statusOverride = null);
    Task<InoSaveProviderResult> SaveProviderCredentialAsync(string? provider, string credential);
}

[NeuronAlias("ino.specialists")]
[DefaultNeuronType("ino.specialists")]
[Internal]
public interface IInoSpecialistsSquads
{
    Task<SpecialistAuthoringOutcome> CreateSpecialistAsync(InoCreateSpecialist request);
    Task<SpecialistAuthoringOutcome> ImportSkillAsync(InoImportSkill request);
    Task<SpecialistProfile?> ReadSpecialistProfileAsync(string conversationId);
    Task EnsureSpecialistSeatedAsync(string conversationId, string? effectiveModel);
    Task<Dictionary<string, AppManifest?>> ReadAppManifestsAsync(string[] appNames);
    Task<SquadCreateOutcome> CreateAndSeatSquadAsync(SquadCreationPlan plan, UserSettingsState settings, string? effectiveModel);
    Task<SquadTasksProjection> ReadTasksAndRunsAsync(string conversationId, bool isSquad, InoEngineerRunSummary[] fallbackRuns);
    Task<string?> CreateSquadTaskAsync(string conversationId, string title, string description, string tag);
    Task TransitionTaskAsync(string taskId, TaskStatus status);
    Task ToggleTaskCheckAsync(string taskId, bool isOn);
    Task<bool> AnswerTaskAskAsync(string taskId, string option);
}

[NeuronAlias("ino.pr-preview-drawer")]
[DefaultNeuronType("ino.pr-preview-drawer")]
[Internal]
public interface IInoPrPreviewDrawer
{
    Task<PrDrawerInspectResult> InspectEngineerRunAsync(string flowId);
    Task<InoDrawerArtifact?> TryRefreshEngineerRunAsync(string flowId);
    Task<PrApproveOutcome> ApproveEngineerPrAsync(string flowId, string expectedSha, string? baseBranch);
    Task<InoDrawerArtifact?> ReadCodeOrchestrationArtifactAsync(string flowId);
    Task<PinArtifactOutcome> PinArtifactAsync(string flowId, string alias, string title, InoDrawerArtifact? existingArtifact);
}

[NeuronAlias("ino.workspace-tools")]
[DefaultNeuronType("ino.workspace-tools")]
[Internal]
public interface IInoWorkspaceTools
{
    Task<InoConnectDbOutcome> ConnectDbAsync(string connectionString);
    Task<InoQueryDbOutcome> QueryDbAsync(string sql, string database);
    Task<string> MakeAsync(string sentence, string defaultTarget);
}
