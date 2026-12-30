# Batch 3 — Chat UX & Reliability (Failed Sends + Inline Edit, Delete & Reply Rerun)

> **PRs Migrated:** `#1080` + `#1093` *(consolidated; **drop duplicate `#1083`** and strip stray `_ci-dotnet.yaml` edits)*
> **Target Branch:** `feat/pgrust-default-and-dynamic-ports`
> **Commit Message:** `feat(chat,ui): failed-send retry/edit/remove & inline message copy, edit, delete, and reply rerun`

---

## 1. Grill Findings & Branch Integration

1. **Deduplicate `#1080` vs `#1083`:**
   - `#1080` is cleaner and more complete (`ClientMessageId` idempotent retry dedup, concurrent retry guard, per-thread `_pendingByThread` / `_errorByThread` across thread switches, inline `Retry`/`Edit`/`Remove`, `DraftRevision` safe draft restoration).
   - Drop `#1083` as a duplicate; optionally preserve transport-level draft recovery in `IcChatComposer` if a send fails before reaching `ChatScreen`.
2. **Unified SDUI Wire Pass (Neuron-First UI Law):**
   - Combine `#1080` and `#1093` wire extensions in one clean pass over `sdk/IntoChat.Sdk.UI/Controls/{Display,Inputs}.cs` and `ui/lib/wire/**`:
     - `ChatBubble`: optional backward-compatible `Failed`, `Sending`, `ErrorText`, `Attachments`, `Actions`, `Edited`, `Deleted`, `IsEditing`, `EditSaveLabel`, `OnEdit`, `OnSaveEdit`, `OnCancelEdit`, `OnDelete`.
     - `ChatComposer`: `DraftRevision` + `OnEditLast` (empty-composer Up Arrow quick-edit).
   - Always verify with `cd ui && dart run tool/generate_wire.dart --verify`.
3. **Seamless Synergy With `TurnPipeline.ComputeHistoryFingerprint` (`4b453a4bb1`):**
   - `Conversation.EditMessageAsync` rejects edits while streaming or on deleted messages, marks `Edited = true`, removes the stale trailing assistant reply when editing the latest non-deleted user turn, and dispatches `AgentTurnRequested` with updated non-deleted history.
   - Because `TurnPipeline` (`4b453a4bb1`) now fingerprints incoming `Conversation` history in `AgentSession.StateBag`, editing or deleting a message automatically invalidates any stale `AgentThreadSession` blob — guaranteeing `Conversation` remains the single source of truth!
4. **Preserve `IcEditableText` & Split `OnChange`/`OnSubmit` (`ca154ee9ca`):**
   - Commit `ca154ee9ca` introduced `ui/lib/controls/inputs/ic_editable_text.dart` and updated `ic_chat_composer.dart`. Merge `#1080`/`#1093` changes into `ic_chat_composer.dart` and `ic_chat_bubble.dart` carefully without regressing text selection or `ic_text_box_selection_test.dart`.
   - Drop the stray `.github/workflows/_ci-dotnet.yaml` hunks from both `#1080` and `#1093`.

---

## 2. File Delta

- **Add:**
  - `software/intochat/chat/Specs/FailedMessageRetryFacts.cs`
  - `software/intochat/chat/Specs/ChatEditDeleteWireFacts.cs`
  - `software/intochat/chat/Specs/MessageEdits.feature`
  - `software/intochat/chat/Specs/Steps/MessageEditSteps.cs`
  - `ui/test/neuron_ui/failed_message_retry_test.dart`
  - `ui/test/neuron_ui/chat_inline_edit_delete_test.dart`
- **Change:**
  - `sdk/IntoChat.Sdk.UI/Controls/Display.cs`
  - `sdk/IntoChat.Sdk.UI/Controls/Inputs.cs`
  - `software/intochat/chat/Internal/ChatScreen.cs`
  - `software/intochat/chat/Internal/Conversation.cs`
  - `software/intochat/chat/Internal/Conversation.CardsAndEdits.cs`
  - `ui/lib/controls/display/ic_chat_bubble.dart`
  - `ui/lib/controls/inputs/ic_chat_composer.dart`
  - `ui/lib/runtime/host/control_view_host.dart`
  - `ui/lib/runtime/host/shell_view_host.dart`
  - `ui/lib/theme/ic_icon.dart`
  - `ui/lib/wire/nodes/control_nodes.dart`
  - `ui/lib/wire/nodes/shell_and_chat_nodes.dart`
  - `ui/lib/wire/parsers/control_node_parser.dart`
  - `ui/lib/wire/parsers/shell_node_parser.dart`

---

## 3. Verification Gate (Mandatory Before Commit)

```powershell
dotnet build IntoChat.slnx -c Release -p:UseSharedCompilation=false
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release --no-build
dotnet test --project software/intochat/chat/IntoChat.Software.Chat.csproj -c Release --no-build
cd ui; dart run tool/generate_wire.dart --verify; flutter analyze; flutter test test/neuron_ui/ test/ic_text_box_selection_test.dart
```
- **Live Visual Check:** Boot desktop app, verify chat bubble Copy/Edit/Delete/Retry rendering via screenshot inspection (`read_file`) and `dart-mcp-server:widget_inspector` (`get_widget_tree`) confirming `NeuronWindowScreen -> IcViewHost`.
