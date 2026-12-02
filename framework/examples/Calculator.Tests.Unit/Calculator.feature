Feature: Calculator Screen
  Deterministic calculator operations on DigitalBrain TestOS.

  Background:
    Given a clean DigitalBrain TestOS
    And the Calculator screen is open

  Scenario: Adding two numbers updates the rendered view
    When I press "7"
    And I press "+"
    And I press "5"
    And I press "="
    Then the calculator display should show "12"
    And signal "synapse.state-changed" is journaled
    And signal "synapse.view-changed" is journaled

  Scenario: Clearing resets the calculator display to zero
    When I press "9"
    And I clear the calculator
    Then the calculator display should show "0"

  Scenario: Dividing by zero is rejected and preserves zero display
    When I press "8"
    And I press "/"
    And I press "0"
    And I press "="
    Then the calculator display should show "0"
    And the last operation was rejected with "Cannot divide by zero."
