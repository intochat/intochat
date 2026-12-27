Feature: Notes & Meeting Recorder (intochat/notes)

  Scenario: Recording >= 20 seconds saves audio + markdown to Storage and emits EpisodeCaptured to Memory
    When "alice" records a 45-second meeting clip and stops recording
    Then raw audio and structured markdown are persisted in IntoChat.Sdk.Storage
    And an "os.memory.episode-captured" signal is emitted with source "intochat/notes" and both StorageRefs

  Scenario: Recording < 20 seconds acts as fast ephemeral dictation with zero Memory pollution
    When "alice" records a 6-second dictation clip and stops recording
    Then a "notes.dictation.completed" signal is emitted with the transcribed text
    And 0 "os.memory.episode-captured" signals are emitted

  Scenario: Notes colored tab rename and slash-menu insertion
    Given the owner opens "app.notes"
    When the owner renames tab "Architecture" to "OS Architecture" and opens the "/" slash menu
    Then the tab displays "OS Architecture" with color "#1F5EFF" and the slash menu offers "Ask Assistant to Draft"
