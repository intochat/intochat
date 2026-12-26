Feature: Settings software notifications and modular neuron screens

  Scenario: Notification inbox deduplicates and tracks unread items
    Given the settings package runtime is running
    When I send a notification "Build Succeeded" with dedupe key "build-1"
    And I send a duplicate notification "Build Succeeded" with dedupe key "build-1"
    Then the inbox contains 1 unread notification titled "Build Succeeded"
    When I mark the notification as read
    Then the inbox has 0 unread notifications

  Scenario: SettingsScreen mounts child AiProvidersScreen and updates routing priority
    Given the settings package runtime is running
    When I open the SettingsScreen and select pane "ai"
    Then the SettingsScreen renders a valid view with title "Settings"
    And the active child pane "ai" renders "AI & Routing"
    When I dispatch routing priority "local-first" to child pane "ai"
    Then the active child pane "ai" shows routing priority "local-first"
