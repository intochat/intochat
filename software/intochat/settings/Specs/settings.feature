Feature: Settings and notifications inbox
  SettingsPackage hosts the SettingsApp screen and the durable NotificationsInbox grain.

  Scenario: Sending and deduplicating notifications in the inbox
    Given the settings package runtime is running
    When I send a notification "Provider Connected" with dedupe key "openrouter-ready"
    And I send a duplicate notification "Provider Connected" with dedupe key "openrouter-ready"
    Then the inbox contains 1 unread notification titled "Provider Connected"
    When I mark the notification as read
    Then the inbox has 0 unread notifications

  Scenario: SettingsApp opens and renders without storage serialization errors
    Given the settings package runtime is running
    When I open the SettingsApp screen
    Then the SettingsApp renders a valid view with title "Settings"
