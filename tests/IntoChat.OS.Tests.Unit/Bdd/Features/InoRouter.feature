Feature: Default Ino Router Behavior
  Standing preference rule learning, /experience routing, and direct streaming replies over TestOS.

  Background:
    Given a clean DigitalBrain TestOS
    And Default Ino behaviors are active

  Scenario: Learning a standing preference rule persists it in owner memory
    When user posts "Always use .NET 11 and Reqnroll BDD" in conversation "main"
    Then memory scope "owner" contains owner rule "Always use .NET 11 and Reqnroll BDD"
    And conversation "main" has an assistant reply containing "Remembered standing rule: Always use .NET 11 and Reqnroll BDD"
    And signal "conversation.assistant-reply-posted" is journaled

  Scenario: Experience slash command routes an ExperienceRequestRouted signal
    When user posts "/experience triage Inspect issue #42" in conversation "main"
    Then signal "conversation.experience-routed" is journaled

  Scenario: Direct message produces a streamed assistant reply
    When user posts "Hello Ino!" in conversation "main"
    Then conversation "main" has an assistant reply containing "Echo: Hello Ino!"
    And signal "conversation.assistant-reply-posted" is journaled
