Feature: Flagship IntoChat Chat Software
  As an IntoChat user
  I want IntoChat.Chat to run on real Neuron<TState> Orleans grains
  So that 1:1 @Ino sessions, reactions, pinning, archiving, and message editing work cleanly over contracts

  Scenario: Booting ChatSoftware opens shelf and streams an @Ino reply
    Given "alice" boots ChatSoftware
    When "alice" creates a chat session titled "Sprint Planning"
    And "alice" sends "Outline the v1 launch checklist" in thread "Sprint Planning"
    And agent "ino" streams chunks "1. Zero-Docker boot | 2. Flagship Chat" and completes the reply
    Then thread "Sprint Planning" contains 2 messages
    And message 2 in thread "Sprint Planning" says "1. Zero-Docker boot 2. Flagship Chat"

  Scenario: Stopping an in-flight reply and managing threads on the shelf
    Given "alice" boots ChatSoftware
    When "alice" creates a chat session titled "Deep Research"
    And "alice" sends "Analyze every module" in thread "Deep Research"
    And agent "ino" begins a reply and streams "Working on part 1..."
    And "alice" stops the active turn in thread "Deep Research"
    Then thread "Deep Research" has no active run
    When "alice" reacts with "🚀" to message 1 in thread "Deep Research"
    And "alice" pins and archives thread "Deep Research"
    Then active shelf does not list "Deep Research"
    And archived shelf lists pinned thread "Deep Research"

  Scenario: Editing and deleting messages preserves revision history without AI coupling
    Given "alice" boots ChatSoftware
    When "alice" creates a chat session titled "Release Notes"
    And "alice" sends "Draft v0.1 notes" in thread "Release Notes"
    And "alice" edits message 1 in thread "Release Notes" to "Final v0.1 release notes"
    Then message 1 in thread "Release Notes" says "Final v0.1 release notes"
    When "alice" deletes message 1 in thread "Release Notes"
    Then message 1 in thread "Release Notes" is marked deleted
