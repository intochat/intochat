Feature: Flagship IntoChat Chat Software
  As an IntoChat user
  I want software/intochat/chat to run on real Neuron<TState> Orleans grains
  So that 1:1 @Ino sessions, declarative ChatScreen UI, reactions, voice summaries, and cross-brain E2EE rooms work seamlessly

  Scenario: Booting ChatSoftware opens shelf, streams an @Ino reply, and syncs declarative ChatScreen
    Given "alice" boots flagship ChatSoftware
    When "alice" creates a chat session titled "Sprint Planning"
    And "alice" sends "Outline the v1 launch checklist" in thread "Sprint Planning"
    Then ChatSoftware emits AgentTurnRequested for "ino" with message "Outline the v1 launch checklist"
    When agent "ino" streams chunks "1. Zero-Docker boot | 2. Flagship Chat" and completes the reply
    Then thread "Sprint Planning" contains 2 messages
    And message 2 in thread "Sprint Planning" says "1. Zero-Docker boot 2. Flagship Chat"
    And "alice" opens declarative ChatScreen and sees "1. Zero-Docker boot 2. Flagship Chat"

  Scenario: Stopping an in-flight reply and reacting or managing threads on the shelf
    Given "alice" boots flagship ChatSoftware
    When "alice" creates a chat session titled "Deep Research"
    And "alice" sends "Analyze every module" in thread "Deep Research"
    And agent "ino" begins a reply and streams "Working on part 1..."
    And "alice" stops the active turn in thread "Deep Research"
    Then thread "Deep Research" has no active run
    When "alice" reacts with "🚀" to message 1 in thread "Deep Research"
    And "alice" renames thread "Deep Research" to "Architecture Notes" and pins it
    And "alice" archives thread "Architecture Notes"
    Then active shelf for "alice" does not list "Architecture Notes"
    And archived shelf for "alice" lists pinned thread "Architecture Notes"

  Scenario: Cross-brain DM and shared room enforce E2EE membership and revoke on unfriend
    Given "alice" and "bob" boot flagship ChatSoftware and pair as friends
    When "alice" opens a direct message with "bob" and sends "Hey Bob, ready for cloud relay?"
    Then "bob" can read "Hey Bob, ready for cloud relay?" from the shared DM
    When "alice" creates a shared room "Design Review" with "bob"
    And "bob" posts "LGTM from Bob's brain" into "alice"'s room "Design Review"
    Then thread "Design Review" for "alice" contains 1 message saying "LGTM from Bob's brain"
    And uninvited "mallory" is denied access to "alice"'s room "Design Review"
    When "alice" unfriends "bob"
    Then "bob" is denied access to "alice"'s room "Design Review"

  Scenario: Editing and deleting messages preserves revision history without AI coupling
    Given "alice" boots flagship ChatSoftware
    When "alice" creates a chat session titled "Release Notes"
    And "alice" sends "Draft v0.1 notes" in thread "Release Notes"
    And "alice" edits message 1 in thread "Release Notes" to "Final v0.1 release notes"
    Then message 1 in thread "Release Notes" says "Final v0.1 release notes"
    When "alice" deletes message 1 in thread "Release Notes"
    Then message 1 in thread "Release Notes" is marked deleted
