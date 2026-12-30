# Batch 3 — Chat UX & Reliability

> **Execution Mode:** `EXECUTE` *(when run by `/goal`; already grilled and approved)*
> **PRs Migrated Manually (Never Merge Directly):** `#1080`, `#1093`, plus 20-line transport retry cherry-picked from `#1083` *(drop all duplicate `#1083` chat code; drop `.github/workflows/_ci-dotnet.yaml` hacks in `#1080`/`#1093`)*
> **Target Branch:** `feat/pgrust-default-and-dynamic-ports`
> **Commit Message:** `feat(chat,ui): failed-send & transport retry, inline edit/delete, Up-Arrow edit-last & edit-and-rerun`
> **Approved Decisions:**
> 1. **Cherry-pick `#1083` Transport Retry (YES):** Include `#1083`'s 20-line generic `ScreenViewModel.retryFailedAction()` + `Try again` button in `NeuronWindowScreen`.
> 2. **Optimistic `Sending…` Flush (YES):** Emit `await ShowEphemeral(State with { ActiveThreadId = threadId, Status = "Sending…" })` immediately on `ChatScreenSendPrompt` before awaiting `PostUserMessageAsync`.
> **Out of Scope:** Frozen `framework/src/DigitalBrain`, `E:\intochat\cloud`, `.github/workflows/_ci-dotnet.yaml`.

---

## 1. Framework, Orleans, MAF & Flutter Grill Findings (Mandatory Fixes Over Raw PRs)

1. **`#1083` Partial Cherry-Pick (Transport-Layer Recovery):**
   - `#1080` handles grain/domain failures inside `ChatScreen`, but if the HTTP `POST /screens/{appId}/act` transport call fails (kernel restart/offline), `ChatScreen` never receives the signal.
   - Add `UiCommand? _failedCommand` + `retryFailedAction()` to `ui/lib/runtime/host/screen_view_model.dart` (clearing `_failedCommand` on `clearActionError()`, SSE push, `load()`, and next `dispatch()`), and render a `Try again` `IcButton` in `ui/lib/shell/neuron_window_screen.dart` whenever `_vm.failedCommand != null`. Drop all duplicate `#1083` `ChatScreen`/`ChatBubble`/`ChatComposer` code.

2. **Mandatory Flutter Fix Over `#1093` — Use `IcEditableText` (NEVER raw `EditableText`):**
   - `#1093` put a raw Flutter `EditableText` inside `IcChatBubble`'s inline editor, breaking desktop click-to-place-caret, drag-to-select, double/triple-click selection, and I-beam cursor.
   - Replace it with `IcEditableText` (`ui/lib/controls/inputs/ic_editable_text.dart`).

3. **Mandatory Unification of `#1080` + `#1093` Collisions:**
   - **`ChatScreen._errorByThread`:** Unify ALL errors (`send`, `load`, `edit`, `delete`) into `Dictionary<string, ThreadErrorState> _errorByThread` with `private sealed record ThreadErrorState(string Message, string? FailedClientMessageId = null, bool CanRetry = true);` (never keep stale `_errorMessage`). Edit/delete validation errors set `CanRetry: false` so they render a clean dismissible error banner without a misleading Reload-Retry button.
   - **`ChatBubble` / `IcChatBubble`:** Unify `#1080` properties (`Failed`, `Sending`, `ErrorText`, `Attachments`, `Actions`) and `#1093` properties (`Edited`, `Deleted`, `IsEditing`, `EditSaveLabel`, `OnEdit`, `OnSaveEdit`, `OnCancelEdit`, `OnDelete`) across `sdk/IntoChat.Sdk.UI/Controls/Display.cs`, `ui/lib/wire/nodes/shell_and_chat_nodes.dart`, `ui/lib/wire/parsers/shell_node_parser.dart`, `ui/lib/runtime/host/shell_view_host.dart`, and `ui/lib/controls/display/ic_chat_bubble.dart` (with full `Equals`/`GetHashCode` and `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault / WhenWritingNull)]`). Pending/failed user bubbles render their explicit `Retry`/`Edit`/`Remove` buttons instead of the persisted hover action bar.
   - **`ChatComposer` / `IcChatComposer`:** Unify `#1080`'s `DraftRevision` (restoring failed draft text without overwriting newly typed text) + attachment-only send support with `#1093`'s `OnEditLast` (Up-Arrow on empty non-streaming composer with closed popover triggers inline edit of latest user message) across `Inputs.cs`, `control_nodes.dart`, `control_node_parser.dart`, `control_view_host.dart`, and `ic_chat_composer.dart`.
   - **Icons (`ui/lib/theme/ic_icon.dart`):** Unify `'pencil' || 'edit' || 'edit-2' || 'edit-3' => LucideIcons.pencil` and `'alert' || 'alert-circle' || 'alert-triangle' || 'triangle-alert' || 'danger' => 'warning'`.

4. **Orleans 10 + Stage 0 MAF Synergy (`Conversation.CardsAndEdits.cs` + `Conversation.cs` + `ChatScreen.cs`):**
   - `Conversation.EditMessageAsync` guards `if (State.ActiveRunId is not null) throw new InvalidOperationException(...)` and rejects editing deleted messages. When editing the latest non-deleted user message that has a trailing non-deleted assistant reply, trim trailing messages (`RemoveRange(idx + 1, ...)`), save + publish `ConversationChanged` + `AgentTurnRequested`, touch thread history, and dispatch rerun via `turnDispatcher.DispatchAsync` with `.Where(static m => !m.Deleted)` filtered history.
   - Stage 0's `TurnPipeline.ComputeHistoryFingerprint` (`4b453a4bb1`) automatically detects the altered history fingerprint and invalidates stale MAF `AgentThreadSession` snapshots so the edited prompt reruns cleanly without stale reply bleed.
   - `Conversation.DeleteMessageAsync` guards `State.ActiveRunId is not null`.
   - `Conversation.cs`: Filter `.Where(static m => !m.Deleted)` in `PostUserMessageAsync` history build AND filter `&& !m.Deleted` in `CompleteReplyAsync` when reading `lastUserPrompt` for `EpisodeCaptured`.
   - `ChatScreen.On(ChatScreenSendPrompt)` (Approved Decision #2): Add `PendingUserMessage` with `IsRetrying: true`, immediately call `await ShowEphemeral(State with { ActiveThreadId = threadId, Status = "Sending…" })`, then call `await SendPendingEntryAsync(threadId, clientMessageId)`. Include `internal Func<string, PostMessageCommand, Task<ChatMessageDto>>? PostMessageOverride` and `ReadPageOverride` for AOT-safe unit testing without reflection. Clear `_editingEntryId` on send, new thread, select thread, and delete thread.
   - Zero `.ConfigureAwait(false)` in `ChatScreen` and `Conversation` grains (`DB0050`).

5. **A11y / Keyboard Focus Fix in `IcChatBubble`:**
   - `#1093` hid desktop actions unless `_hovered || isCompact || _confirmingDelete` and wrapped them in `IgnorePointer(ignoring: !showActions)`, trapping keyboard-only users.
   - Track `_actionsFocused` via `Focus(onFocusChange: (f) => setState(() => _actionsFocused = f))`, compute `showActions = _hovered || _actionsFocused || isCompact || _confirmingDelete`, do NOT block keyboard focus traversal with `IgnorePointer` when focused, and wrap `Failed to send` status text in `Semantics(liveRegion: true)` (upgraded to `IcLiveStatus` in Stage 4). Cancel `_copiedTimer` in `dispose()`.

---

## 2. Exact File Delta

### Delete
- None

### Add (6 files)
- `software/intochat/chat/Specs/FailedMessageRetryFacts.cs`
- `software/intochat/chat/Specs/ChatEditDeleteWireFacts.cs`
- `software/intochat/chat/Specs/MessageEdits.feature`
- `software/intochat/chat/Specs/Steps/MessageEditSteps.cs`
- `ui/test/neuron_ui/failed_message_retry_test.dart`
- `ui/test/neuron_ui/chat_inline_edit_delete_test.dart`

### Change (16 files)
- `sdk/IntoChat.Sdk.UI/Controls/Display.cs`
- `sdk/IntoChat.Sdk.UI/Controls/Inputs.cs`
- `software/intochat/chat/Internal/ChatScreen.cs`
- `software/intochat/chat/Internal/Conversation.CardsAndEdits.cs`
- `software/intochat/chat/Internal/Conversation.cs`
- `ui/lib/controls/display/ic_chat_bubble.dart`
- `ui/lib/controls/inputs/ic_chat_composer.dart`
- `ui/lib/runtime/host/control_view_host.dart`
- `ui/lib/runtime/host/shell_view_host.dart`
- `ui/lib/runtime/host/screen_view_model.dart`
- `ui/lib/shell/neuron_window_screen.dart`
- `ui/lib/theme/ic_icon.dart`
- `ui/lib/wire/nodes/control_nodes.dart`
- `ui/lib/wire/nodes/shell_and_chat_nodes.dart`
- `ui/lib/wire/parsers/control_node_parser.dart`
- `ui/lib/wire/parsers/shell_node_parser.dart`

---

## 3. Core `Old Code -> New Code`

### 3.1 Unified `ChatBubble` & `ChatComposer` (`sdk/IntoChat.Sdk.UI/Controls/`)

```csharp
// sdk/IntoChat.Sdk.UI/Controls/Display.cs
public sealed record ChatBubble(
    string Key, string Role, string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AuthorName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BrandAsset = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ModelLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CopyText = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Node>? Content = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Failed = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Sending = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ErrorText = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Attachments = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Node>? Actions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Edited = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Deleted = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsEditing = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EditSaveLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnEdit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnSaveEdit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnCancelEdit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnDelete = null) : Node;

// sdk/IntoChat.Sdk.UI/Controls/Inputs.cs (ChatComposer additions)
// Add: int DraftRevision = 0, Command? OnEditLast = null (included in Equals + GetHashCode).
```

### 3.2 `ChatScreen.cs` Unified Error State & Optimistic Send

```csharp
// software/intochat/chat/Internal/ChatScreen.cs
private sealed record ThreadErrorState(string Message, string? FailedClientMessageId = null, bool CanRetry = true);

// On(ChatScreenSendPrompt):
GetOrCreatePendingList(threadId).Add(pending);
await ShowEphemeral(State with { ActiveThreadId = threadId, Status = "Sending…" });
await SendPendingEntryAsync(threadId, clientMessageId);

// On(ChatScreenSaveEditMessage) & On(ChatScreenDeleteMessage):
// On catch: _errorByThread[threadId] = new ThreadErrorState(ex.Message, FailedClientMessageId: null, CanRetry: false);
```

### 3.3 `Conversation.CardsAndEdits.cs` & `Conversation.cs`

```csharp
// software/intochat/chat/Internal/Conversation.CardsAndEdits.cs
if (State.ActiveRunId is not null)
{
    throw new InvalidOperationException("Cannot edit a message while an assistant reply is streaming.");
}
// When editing latest non-deleted user message with trailing non-deleted assistant reply:
// updatedMessages.RemoveRange(idx + 1, updatedMessages.Count - (idx + 1));
// SaveAndPublishAsync(next, [new ConversationChanged(...), ..dispatchedTurns], ct);
// Build history with .Where(static m => !m.Deleted) and dispatch via turnDispatcher.DispatchAsync(...).

// software/intochat/chat/Internal/Conversation.cs (CompleteReplyAsync)
var lastUserPrompt = State.Messages.LastOrDefault(m => m.Role == "user" && !m.Deleted)?.Text ?? string.Empty;
```

### 3.4 `IcChatBubble`, `IcChatComposer`, `ScreenViewModel` & `NeuronWindowScreen`

```dart
// ui/lib/controls/display/ic_chat_bubble.dart
IcEditableText(
  controller: _editController!,
  focusNode: _editFocusNode!,
  maxLines: 8,
  minLines: 1,
  style: t.type.body,
  cursorColor: t.colors.accent,
  backgroundCursorColor: t.colors.border,
  selectionColor: t.colors.accentSoft,
  onChanged: (_) { if (_editError != null) setState(() => _editError = null); },
)
// Focus(onFocusChange: (f) => setState(() => _actionsFocused = f))
// showActions = _hovered || _actionsFocused || isCompact || _confirmingDelete
// Wrap failed error text in Semantics(liveRegion: true, child: ...)
```

```dart
// ui/lib/runtime/host/screen_view_model.dart (#1083 cherry-pick)
UiCommand? _failedCommand;
UiCommand? get failedCommand => _failedCommand;

Future<void> retryFailedAction() async {
  final cmd = _failedCommand;
  if (_disposed || cmd == null) return;
  await dispatch(cmd);
}
```

---

## 4. Unit, BDD & Flutter Widget Test Matrix

| Test File | Required Assertions |
| --- | --- |
| `FailedMessageRetryFacts.cs` | Failed send preserves pending bubble + attachments; Retry reuses same `ClientMessageId` (idempotent in `Conversation.PostUserMessageAsync`); Edit restores draft + bumps `DraftRevision` + restores attachments; Remove clears pending bubble; optimistic `Sending…` renders before RPC completion; per-thread error isolation; load error shows retry banner. |
| `ChatEditDeleteWireFacts.cs` + `MessageEdits.feature` | Inline edit of older user message updates in place (`Edited = true`); edit of latest user message trims trailing assistant reply and dispatches rerun; edit/delete rejected while `ActiveRunId != null`; deleted messages excluded from LLM history and rendered as `Message deleted`. |
| `failed_message_retry_test.dart` | `IcChatBubble` failed/sending states; `IcChatComposer` `draftRevision` restoration without wiping typed text; attachment-only submit; `ScreenViewModel.retryFailedAction()` + `NeuronWindowScreen` `Try again` button on transport failure. |
| `chat_inline_edit_delete_test.dart` | `IcEditableText` inline editing (Enter saves, Shift+Enter newline, Escape cancels, empty validation); keyboard focus reveal (`_actionsFocused`); inline delete confirmation (`Delete message?`); Up-Arrow on empty `IcChatComposer` triggering `onEditLast`. |

---

## 5. Mandatory 100% Delivery Verification Gate & Pitfalls

```powershell
# 1. C# Release build & tests
dotnet build IntoChat.slnx -c Release -p:UseSharedCompilation=false
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release --no-build
dotnet test --project software/intochat/chat/IntoChat.Software.Chat.csproj -c Release --no-build

# 2. Flutter wire parity, static analysis & widget tests
cd ui
dart run tool/generate_wire.dart --verify
flutter analyze
flutter test
```

- **Live Desktop & Visual Verification:** Boot `intochat (IntoChat.Launcher)`, connect `dart-mcp-server:vm_service`, confirm `dart-mcp-server:get_runtime_errors` returns `No runtime errors found`, inspect `dart-mcp-server:widget_inspector` (`NeuronWindowScreen -> IcViewHost`), and capture + visually inspect a PNG screenshot (`read_file`) of inline edit and failed-send retry states.
- **Pitfalls:**
  - CRLF for `.cs`/`.md`/`.feature`, LF for `.dart`.
  - Zero `.ConfigureAwait(false)` in `ChatScreen` and `Conversation` grains (`DB0050`).
  - Never use raw `EditableText` in `IcChatBubble` — always `IcEditableText`.
  - Keep every `.dart` file under 620 LOC (`sovereign_ui_purity_test.dart` — extract a private helper widget/file if `ic_chat_bubble.dart` approaches 550 LOC).
