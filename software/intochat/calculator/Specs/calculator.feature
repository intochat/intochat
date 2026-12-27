Feature: Deterministic Scientific Calculator Software
  As an IntoChat user and reactive DigitalBrain script author
  I want intochat/calculator to evaluate mathematical expressions deterministically, persist its tape across grain restarts, and publish reactive signals
  So that CommandPalette inline "=" math, @Ino tools, and the Calculator window share one truthful state

  Background:
    Given "alice" boots CalculatorSoftware with MaxTapeEntries 3 and SignificantDigits 10

  Scenario Outline: Operator precedence, right-associative exponents, unary signs, and parentheses
    When "alice" evaluates "<expression>"
    Then the evaluation succeeds with formatted result "<expected>"
    And a "calculator.evaluated" signal is emitted with result "<expected>"

    Examples:
      | expression            | expected |
      | 2 + 3 * 4             | 14       |
      | (2 + 3) * 4           | 20       |
      | 2 ^ 3 ^ 2             | 512      |
      | -5 + -(3 * -2)        | 1        |
      | (10.5 - 3.5) / 2 + 1  | 4.5      |

  Scenario Outline: Invalid and non-finite expressions fail cleanly without polluting the history tape
    Given "alice" evaluates "40 + 2"
    When "alice" evaluates "<bad_expression>"
    Then the evaluation fails with error containing "<error_fragment>"
    And the calculator history tape still contains exactly 1 entry "40 + 2 = 42"

    Examples:
      | bad_expression | error_fragment              |
      |                | Expression cannot be empty  |
      | 10 / (5 - 5)   | Division by zero            |
      | (2 + 3         | Missing closing parenthesis |
      | 10 ^ 1000      | Result is not finite        |
      | 2 + abc        | Expected number             |

  Scenario: Bounded history tape respects IntoChatOS:Software:intochat:calculator MaxTapeEntries and survives grain deactivation
    When "alice" evaluates "1 + 1"
    And "alice" evaluates "2 + 2"
    And "alice" evaluates "3 + 3"
    And "alice" evaluates "4 + 4"
    And the calculator grain is deactivated and reactivated
    Then the calculator history tape contains exactly:
      | Expression | Result |
      | 2 + 2      | 4      |
      | 3 + 3      | 6      |
      | 4 + 4      | 8      |

  Scenario: Calculator UI v5 screen renders 4x5 keypad and persists tabular tape
    When the owner evaluates "(128 * 4) + 32" on "app.calculator"
    Then "app.calculator" displays "544" in the 4x5 keypad view and tabular tape
