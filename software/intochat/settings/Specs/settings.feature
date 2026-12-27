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
    And the active child pane "ai" renders "AI & Providers"
    When I dispatch routing priority "local-first" to child pane "ai"
    Then the active child pane "ai" shows routing priority "local-first"

  Scenario: Navigating all 9 Settings sections preserves the 248px searchable sidebar
    Given the settings package runtime is running
    When the owner navigates all 9 Settings sections from "general" to "danger"
    Then "nav:settings" remains mounted with sidebar width 248 on every section
    And searching settings for "Vault" filters the sidebar to "API Keys & Vault"

  Scenario: Adding, rotating, and removing an API key through isolated SecureWindow
    Given the settings package runtime is running with a vault port
    When the owner submits secret "OPENROUTER_API_KEY" with value "sk-or-v1-secret-9c4e" in "app.vault-prompt"
    Then "OPENROUTER_API_KEY" appears masked as "••••9c4e" in Settings section "vault" with zero plaintext "sk-or-v1-secret-9c4e"
    When the owner rotates "OPENROUTER_API_KEY" to "sk-or-v1-rotated-8f2a"
    Then "OPENROUTER_API_KEY" appears masked as "••••8f2a" in Settings section "vault" with zero plaintext "sk-or-v1-rotated-8f2a"
    When the owner removes "OPENROUTER_API_KEY" from Settings section "vault"
    Then "OPENROUTER_API_KEY" is revoked from the vault port immediately
