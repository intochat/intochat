Feature: 5-Mode Sovereign & Shared Chat Software (intochat/chat)
  As an IntoChat user
  I want Direct @Ino, Custom @Specialists, Multi-Agent Squad Rooms, 1:1 E2EE Friend DMs, and Shared Group Rooms to run over pure OS SDKs
  So that conversations stream smoothly, interactive cards work from keyboard/UI, settled turns index into Memory with StorageRefs, and shared rooms never leak owner-private authority

  Background:
    Given "alice" boots ChatSoftware with MaxRecentMessages 100

  Scenario: Mode 1 — Direct @Ino turn streams chunks, stores verbatim transcript StorageRef in CAS, and emits EpisodeCaptured to Memory SDK
    When "alice" creates an assistant thread titled "Architecture Review" with agent "ino"
    And "alice" posts "Check our Orleans grain boundaries" in "Architecture Review"
    Then an "os.ai.turn.requested" signal is emitted for agent "ino" with authority "OwnerTrusted(owner)"
    When agent "ino" begins a reply, streams "1. Single-writer turns | 2. Zero ConfigureAwait(false)", and completes
    Then thread "Architecture Review" has 2 messages and no active run
    And an "os.memory.episode-captured" signal is emitted with scope "owner" and a valid FastCDC TranscriptCid readable from ICasStore

  Scenario: Mode 2 — Custom @Specialist thread isolates memory scope to agent:{handle}
    When "alice" creates a specialist thread titled "Tax Prep" with specialist "tax-advisor"
    And "alice" posts "Summarize Q4 deductions" in "Tax Prep"
    Then an "os.ai.turn.requested" signal is emitted for agent "tax-advisor" with authority "OwnerTrusted(agent:tax-advisor)"

  Scenario: Mode 3 — Multi-Agent Squad Room routes @mentions to specific seated specialists or defaults to lead @Ino
    Given "alice" creates a squad room "Launch Squad" led by "ino" seating specialists "architect, qa"
    When "alice" posts "@architect @qa verify the AOT publish gate" in "Launch Squad"
    Then "os.ai.turn.requested" signals are emitted for "architect" and "qa" in "Launch Squad"

  Scenario: Mode 4 & 5 — CrossBrainShared E2EE Room confines @Ino strictly to SharedRoomOnly authority and rejects uninvited callers
    Given "alice" creates a shared room "Design Sync" with friend "bob" ("b1-bob") and Room-Only @Ino enabled
    When external caller "mallory" ("b1-mallory") attempts to read or post in "Design Sync"
    Then the call is rejected with UnauthorizedAccessException
    When invited friend "bob" ("b1-bob") posts "@ino summarize what we just agreed in this room" in "Design Sync"
    Then an "os.ai.turn.requested" signal is emitted for "ino" with authority "SharedRoomOnly(Design Sync)"
    And the emitted turn authority forbids owner memory, host filesystem, and owner secret slots

  Scenario: Interactive Approval & Choice cards settle deterministically with editable pre-filled fields
    Given "alice" has an active thread "Deploy" where "ino" posts an ApprovalCard "approve-prod" with field "environment=staging"
    When "alice" edits card "approve-prod" field "environment" to "production" and approves
    Then card "approve-prod" in thread "Deploy" is settled as "Approved" with "environment=production"
    And a "chat.card.answered" signal is emitted for reactive workflows

  Scenario: Barge-in / Stop cancels in-flight streaming cleanly without losing partial context or corrupting revision numbers
    Given "alice" creates an assistant thread "Long Analysis" and posts "Analyze all 28 packages"
    And agent "ino" begins a reply and streams "Analyzing package 1..."
    When "alice" stops the active turn in "Long Analysis"
    Then thread "Long Analysis" has no active run and emits "os.ai.turn.cancelled"

  Scenario: ClientMessageId idempotency, reactions, message edits, soft-delete, shelf pinning/folders, and grain deactivation durability
    When "alice" creates an assistant thread "Notes" and posts "Draft 1" with ClientMessageId "msg-001"
    And "alice" retries posting "Draft 1" with the same ClientMessageId "msg-001"
    Then thread "Notes" contains exactly 1 message
    When "alice" reacts with "🔥" to message 1, edits it to "Final Draft", pins "Notes" into folder "Work", and archives it
    And the ChatShelf and Conversation neurons are deactivated and reactivated
    Then archived shelf folder "Work" lists pinned thread "Notes" whose message 1 says "Final Draft" with reaction "🔥"
