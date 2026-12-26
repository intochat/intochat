Feature: Chat history organization
  The owner organizes assistant threads in IChatHistory.

  Scenario: Pinning and organizing threads in chat history
    Given the chat workspace is running
    When I create assistant threads:
      | title          |
      | Sprint Notes   |
      | Release Check  |
    And I pin "Sprint Notes" and move it to folder "Work"
    And I rename "Release Check" to "Release Checklist"
    Then history lists "Sprint Notes" first in folder "Work"
    And history contains "Release Checklist"

  Scenario: Archiving and deleting threads removes them from active history
    Given the chat workspace is running
    When I create assistant threads:
      | title      |
      | Old Draft  |
      | Scratchpad |
    And I archive "Old Draft"
    And I delete "Scratchpad"
    Then active history excludes "Old Draft" and "Scratchpad"
    And archived history still includes "Old Draft"
