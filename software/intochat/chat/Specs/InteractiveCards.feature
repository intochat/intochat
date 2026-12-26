Feature: Interactive cards and message edits
  Assistant replies can attach interactive cards that users approve or reject.

  Scenario: Approving an interactive card updates its status and emits CardAnswered
    Given the chat workspace is running
    And I start a direct assistant chat "Approvals"
    When I post "Write report.xlsx"
    And "ino" completes the reply with card "card-1" titled "Write file"
    And I approve card "card-1"
    Then card "card-1" has status "Approved"
    And a CardAnswered signal was published for "card-1"
