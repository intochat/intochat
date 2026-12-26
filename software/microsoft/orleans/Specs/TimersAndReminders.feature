Feature: Orleans activation timers and durable reminders
  ActivationTimer validates schedules and stops cleanly; DurableReminder validates due time and period bounds.

  Scenario: ActivationTimer starts and stops cleanly for a valid one-shot schedule
    Given an ActivationTimer with minimum period 10 ms
    When I start the timer with due time 50 ms and no period
    And I stop the timer
    Then no schedule validation error occurred

  Scenario: ActivationTimer rejects a period below the configured minimum
    Given an ActivationTimer with minimum period 1000 ms
    When I attempt to start the timer with due time 50 ms and period 100 ms
    Then an ArgumentOutOfRangeException is thrown

  Scenario: DurableReminder rejects a non-positive period
    Given a DurableReminder instance
    When I attempt to start the reminder with due time 50 ms and period 0 ms
    Then an ArgumentOutOfRangeException is thrown
